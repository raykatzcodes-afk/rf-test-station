using System.Diagnostics;
using System.Text;
using Contracts;
using GenericTester.Testing;
using Instruments.Interfaces;
using Instruments.Simulated;
using Labels;
using SecsGem;

namespace GenericTester.Screens;

/// <summary>What the operator chose before pressing Start.</summary>
public sealed record RunOrder(Stage Stage, string Product, string Operator, string WorkOrder, DeviceFault Fault = DeviceFault.None);

/// <summary>
/// One slot: runs a plan, keeps what the screen shows, and passes the result on (MES, factory host,
/// label, report file). Runs happen on worker threads; pages redraw on <see cref="Changed"/>.
/// </summary>
public sealed class SlotState : IRunObserver
{
    readonly StationServices station;
    readonly StringBuilder log = new();
    readonly Stopwatch clock = new();
    int busy;
    CancellationTokenSource? cancel;

    public SlotState(int slotNumber, bool enabled, StationServices station)
    {
        SlotNumber = slotNumber;
        Enabled = enabled;
        this.station = station;
        Live = new LiveFeed(this, station.Rack);
    }

    /// <summary>Raised on a worker thread when anything on screen may have changed.</summary>
    public event Action? Changed;

    public int SlotNumber { get; }
    public bool Enabled { get; set; }
    /// <summary>Live measurement from this slot's supply.</summary>
    public LiveFeed Live { get; }
        ///adding pointer to my own hand written state machine
    public SlotStateMachine Machine { get; } = new();
    public bool Running { get; private set; }
    public Outcome? LastOutcome { get; private set; }
    public string FailureCode { get; private set; } = "";
    public Readings Readings { get; private set; } = new();
    public string LabelImage { get; private set; } = "";
    public int StepsPlanned { get; private set; } = 1;
    public int StepsDone { get; private set; }
    public TimeSpan Elapsed => clock.Elapsed;
    public string Traffic => station.Rack.BySlot[SlotNumber].TrafficLog;

    public string Log
    {
        get { lock (log) return log.ToString(); }
    }

    /// <summary>Runs the stage's plan on the unit in the nest, then passes the result on.</summary>
    /// <returns>How it ended, or null when the slot was busy or switched off and nothing ran.</returns>
    public async Task<Outcome?> Run(RunOrder order)
    {
        if (!Enabled || Interlocked.Exchange(ref busy, 1) == 1) return null;
        using var cancelling = new CancellationTokenSource();
        try
        {
            Begin(cancelling);
            await Execute(order, cancelling.Token);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"Slot {SlotNumber}: {ex}");
            LastOutcome = Outcome.Faulted;
            Write("STATION FAULT: " + ex.Message);
        }
        finally
        {
            clock.Stop();
            cancel = null;
            //have my state machine handle faults otherwise finish
            bool stationProblem = LastOutcome == Outcome.Faulted || FailureCode == FailureCodes.SelfTest;
            Machine.Handle(stationProblem ? SlotStateEvent.Fault : SlotStateEvent.Finish);
            
            Running = false;
            Volatile.Write(ref busy, 0);
            Changed?.Invoke();
        }
        return LastOutcome;
    }

    public void Cancel()
    {
        try
        {
            cancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run ended just as the button was pressed.
        }
    }

    void Begin(CancellationTokenSource cancelling)
    {
        lock (log) log.Clear();
        (LastOutcome, FailureCode, LabelImage, StepsDone, StepsPlanned) = (null, "", "", 0, 1);
        Readings = new Readings();
        cancel = cancelling;
        //Calling my state machine "machine"
        Machine.Handle(SlotStateEvent.Reset);
        Machine.Handle(SlotStateEvent.Load);
        Running = true;
        clock.Restart();
        Changed?.Invoke();
    }

    async Task Execute(RunOrder order, CancellationToken cancellationToken)
    {
        var startedUtc = DateTime.UtcNow;
        var instruments = station.Rack.BySlot[SlotNumber];
        var context = RunContext.For(order.Product, instruments, station.Config, station.Mes, station.Timings);
        var plan = TestPlans.For(order.Stage);
        Readings = context.Readings;
        StepsPlanned = plan.Count;
        Write($"{order.Stage} run on slot {SlotNumber}, {startedUtc:yyyy-MM-dd HH:mm:ss} UTC");
        Write($"Product {order.Product}, work order {order.WorkOrder}, operator {order.Operator}\n");

        if (instruments is ISimulatedFixture nest)
        {
            var product = context.Product;
            nest.InsertDevice(order.Fault, new FilterSpec(product.CenterMHz, product.MinBandwidthMHz, product.MaxLossDb), boardTested: order.Stage == Stage.EOL);
        }

        await station.Gem.ReportTestStarted(SlotNumber, order.Stage.ToString());
        //have my state machine handle the start of the slot state
        Machine.Handle(SlotStateEvent.Start);
        var verdict = await TestRunner.Run(plan, context, this, cancellationToken);
        clock.Stop();
        FailureCode = verdict.FailureCode;
        LastOutcome = verdict.Outcome;
        Write($"\n{verdict.Outcome.ToString().ToUpperInvariant()} after {clock.Elapsed.TotalSeconds:0.0} s"
            + (FailureCode == "" ? "" : $" with code {FailureCode}: {FaultCatalog.Describe(FailureCode)}"));

        // A cancelled run says nothing about the unit, so only the station keeps a record of it.
        if (verdict.Outcome is Outcome.Passed or Outcome.Failed) await PassOn(order, context, startedUtc);
        if (!station.Reports.Save(SlotNumber, startedUtc, Readings.SerialNumber, verdict.Outcome, Log))
            Write("The report file could not be saved");
    }

    async Task PassOn(RunOrder order, RunContext context, DateTime startedUtc)
    {
        bool passed = LastOutcome == Outcome.Passed;
        var report = new RunReport
        {
            StationId = station.Config.Identity.Id,
            Slot = SlotNumber,
            Stage = order.Stage.ToString(),
            TestedAtUtc = startedUtc,
            CycleTimeMs = (int)clock.ElapsedMilliseconds,
            Passed = passed,
            FailureCode = FailureCode,
            SerialNumber = Readings.SerialNumber,
            ProductCode = context.Product.Code,
            FirmwareVersion = Readings.Firmware,
            WorkOrder = order.WorkOrder,
            Operator = order.Operator,
            CenterFrequencyMHz = Rounded(Readings.Filter?.CenterMHz, 1),
            InsertionLossDb = Rounded(Readings.Filter?.LossDb, 2),
            BandwidthMHz = Rounded(Readings.Filter?.WidthMHz, 1),
        };

        Write(await station.Mes.UploadAsync(report)
            ? "MES: stored"
            : "MES: NOT STORED. Set this unit aside and tell your supervisor.");

        bool acknowledged = await station.Gem.ReportTestCompleted(SlotNumber, report.SerialNumber, report.Stage, passed, FailureCode, report.CycleTimeMs);
        Write(acknowledged ? "Factory host: S6F11 acknowledged" : "Factory host: no answer to S6F11");
        if (FailureCode == FailureCodes.SelfTest)
            await station.Gem.SendAlarm(GemEquipment.SelfTestAlarm, true, $"Slot {SlotNumber}: an instrument did not answer");

        if (passed && order.Stage == Stage.EOL)
        {
            var printer = station.Config.Slots.Single(s => s.Number == SlotNumber).Printer;
            var data = new LabelData(report.SerialNumber, report.ProductCode, report.FirmwareVersion, startedUtc);
            var receipt = await Blocking.Run(() => station.Labels.Make(data, SlotNumber, printer));
            LabelImage = receipt.Svg;
            Write((receipt.Done ? "Label: " : "Label: NOT PRINTED. ") + receipt.Message);
        }
    }

    static double? Rounded(double? value, int digits) => value is { } v ? Math.Round(v, digits) : null;

    void IRunObserver.StepStarted(int index, TestStep step) => Write($"{index + 1}. {step.Name}");

    void IRunObserver.StepFinished(int index, TestStep step, StepResult result)
    {
        StepsDone = index + 1;
        string mark = result.Verdict switch
        {
            Verdict.Ok => "ok",
            Verdict.Skipped => "skipped",
            Verdict.LoggedOnly => "logged only, not a reading of the unit",
            _ => "BAD",
        };
        foreach (string line in result.Note.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            Write("      " + line);
        Write("      " + mark);
    }

    void Write(string line)
    {
        lock (log) log.Append(line).Append('\n');
        Changed?.Invoke();
    }
}

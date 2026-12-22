using System.Diagnostics;
using GenericTester.Testing;
using Instruments;
using Instruments.Interfaces;

namespace GenericTester.Screens;

/// <summary>
/// One slot's live measurement, shared by everything that draws it (the noise graph, the slot's live
/// view, any number of browsers), because an instrument can only stream once at a time. It steps
/// aside while the slot runs a test on that instrument, and carries on afterwards.
/// </summary>
public sealed class LiveFeed
{
    public const int FrameMilliseconds = 200;
    /// <summary>Frames kept: one minute.</summary>
    public const int History = 300;

    readonly SlotState slot;
    readonly ISlotRack slots;
    readonly object gate = new();
    CancellationTokenSource? stop;
    Task run = Task.CompletedTask;
    bool stoppedByUser, resumeAfterTest;

    public LiveFeed(SlotState slot, ISlotRack slots)
    {
        this.slot = slot;
        this.slots = slots;
        slot.Changed += OnSlotChanged;
    }

    /// <summary>Raised on a worker thread for each new frame and when the feed starts or stops.</summary>
    public event Action? Changed;

    /// <summary>The last minute, oldest first. A new list each time, so it is safe to read while drawing.</summary>
    public IReadOnlyList<LiveFrame> Frames { get; private set; } = Array.Empty<LiveFrame>();
    public bool Running { get; private set; }
    public string Error { get; private set; } = "";
    /// <summary>Whether the supply's output is on while the feed runs.</summary>
    public bool PowerOn { get; private set; }

    ISlotInstruments Cluster => slots.BySlot[slot.SlotNumber];
    public bool Available => Cluster.PowerSupply is ILiveSupply;
    /// <summary>False when the numbers are made up by the simulator.</summary>
    public bool IsRealInstrument => !Cluster.SupplyMeasuresDevice;

    /// <summary>Starts unless somebody stopped it on purpose or it failed. For pages that want it running.</summary>
    public void AutoStart()
    {
        if (!stoppedByUser && Error.Length == 0) Start();
    }

    public void Start()
    {
        lock (gate)
        {
            if (Running || Cluster.PowerSupply is not ILiveSupply supply || (IsRealInstrument && slot.Running)) return;
            Running = true;
            stoppedByUser = false;
            Error = "";
            stop = new CancellationTokenSource();
            var token = stop.Token;
            bool power = PowerOn;
            run = Task.Factory.StartNew(() => Run(supply, power, token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        Changed?.Invoke();
    }

    /// <summary>Stops, and completes once the instrument is free.</summary>
    public Task Stop()
    {
        stoppedByUser = true;
        resumeAfterTest = false;
        return Cancel();
    }

    /// <summary>Switches the supply's output on or off for the feed, restarting it if it is running.</summary>
    public async Task SetPower(bool on)
    {
        bool wasRunning = Running;
        if (wasRunning) await Cancel();
        PowerOn = on;
        if (wasRunning) Start();
    }

    Task Cancel()
    {
        lock (gate)
        {
            stop?.Cancel();
            return run;
        }
    }

    void OnSlotChanged()
    {
        if (slot.Running)
        {
            if (!Running || !IsRealInstrument || resumeAfterTest) return;
            resumeAfterTest = true;
            Cancel();
        }
        else if (resumeAfterTest && !Running)
        {
            resumeAfterTest = false;
            Start();
        }
    }

    void Run(ILiveSupply live, bool power, CancellationToken cancellationToken)
    {
        var supply = power ? live as IPowerSupply : null;
        try
        {
            supply?.SetVoltage(TestPlans.SupplyVolts);
            supply?.SetOutput(true);
            live.Stream(FrameMilliseconds, frame =>
            {
                Frames = Frames.Skip(Math.Max(0, Frames.Count - History + 1)).Append(frame).ToArray();
                Changed?.Invoke();
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is Instruments.Transport.InstrumentException or InvalidOperationException or IOException)
        {
            Trace.TraceError("Live feed stopped: " + ex.Message);
            Error = ex.Message;
        }
        finally
        {
            try
            {
                // When a test took over, it does its own switching: don't cut its power.
                if (!slot.Running) supply?.SetOutput(false);
            }
            catch (Instruments.Transport.InstrumentException)
            {
                // Unplugged: it has no output to switch off.
            }
            lock (gate)
            {
                stop?.Dispose();
                stop = null;
                Running = false;
            }
            Changed?.Invoke();
        }
    }
}

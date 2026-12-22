using System.Globalization;
using Instruments.Interfaces;

namespace Instruments.Simulated;

/// <summary>The fixture's nest: holds whichever simulated device is in the slot right now.</summary>
public class SimulatedNest
{
    public SimulatedDevice? Device { get; set; }
    /// <summary>Whether the slot's supply is on. A device put in the nest while it is on powers up.</summary>
    public bool SupplyOn { get; set; }
    public bool[] Relays { get; } = new bool[8];
}

/// <summary>
/// Power supply driven by SCPI text, the way a real one is over VISA. The driver above only builds
/// command strings; swapping in a real transport would not change it.
/// </summary>
public class ScpiPowerSupply : IPowerSupply, ILiveSupply
{
    readonly Func<string, string> query;

    /// <param name="query">Sends one SCPI line and returns the answer ("" for commands).</param>
    public ScpiPowerSupply(Func<string, string> query) => this.query = query;

    public string Identify() => query("*IDN?");
    public void SetVoltage(double volts) => query("VOLT " + volts.ToString("0.###", CultureInfo.InvariantCulture));
    public void SetOutput(bool on) => query("OUTP:STAT " + (on ? "1" : "0"));
    public double MeasureCurrentMa() =>
        double.Parse(query("MEAS:CURR?"), CultureInfo.InvariantCulture) * 1000;

    /// <summary>
    /// Made-up live data so the live view works with no hardware: the supply's current with some
    /// ripple, a noise floor that drifts slowly, a 50 Hz square wave on D0, random noise on D1, and the other lines low.
    /// </summary>
    public void Stream(int frameMilliseconds, Action<LiveFrame> onFrame, CancellationToken cancellationToken)
    {
        int samples = frameMilliseconds * (ILiveSupply.SamplesPerSecond / 1000);
        var builder = new LiveFrameBuilder(samples);
        long n = 0;
        while (!cancellationToken.WaitHandle.WaitOne(frameMilliseconds))
        {
            double current = MeasureCurrentMa();
            double floor = 0.0002 * (1 + 0.4 * Math.Sin(n / 1_500_000.0) + 0.15 * Random.Shared.NextDouble());
            for (int i = 0; i < samples; i++, n++)
            {
                double ripple = (current * 0.03 + floor) * (Random.Shared.NextDouble() * 2 - 1);
                int bits = (n / 1000 % 2 == 0 ? 1 : 0) | (Random.Shared.Next(400) == 0 ? 2 : 0);
                if (builder.Add(current + ripple, (byte)bits) is { } frame) onFrame(frame);
            }
        }
    }
}

/// <summary>The instrument end of the SCPI link for the simulated supply.</summary>
public class SimulatedScpiSupply
{
    readonly SimulatedNest nest;
    bool output;

    public SimulatedScpiSupply(SimulatedNest nest) => this.nest = nest;

    public string Query(string command)
    {
        if (command.Trim().StartsWith("VOLT ", StringComparison.OrdinalIgnoreCase)) return "";
        switch (command.Trim().ToUpperInvariant())
        {
            case "*IDN?":
                return "GENERIC,PSU-3005,SIM0001,1.0";
            case "OUTP:STAT 1":
                output = true;
                nest.SupplyOn = true;
                if (nest.Device is not null) nest.Device.Powered = true;
                return "";
            case "OUTP:STAT 0":
                output = false;
                nest.SupplyOn = false;
                if (nest.Device is not null) nest.Device.Powered = false;
                return "";
            case "OUTP:STAT?":
                return output ? "1" : "0";
            case "MEAS:CURR?":
                double amps = output && nest.Device is not null ? nest.Device.CurrentMa / 1000 : 0;
                return amps.ToString("F4", CultureInfo.InvariantCulture);
            default:
                return "ERR -113,\"Undefined header\"";
        }
    }
}

public class SimulatedFixtureIo : IFixtureIo
{
    public const int Rail1V8Switch = 1;
    public const int Rail3V3Switch = 2;
    public const double AdcReferenceVolts = 5.0;
    public const int AdcCounts = 1024;
    readonly SimulatedNest nest;

    public SimulatedFixtureIo(SimulatedNest nest) => this.nest = nest;

    public int SwitchCount => nest.Relays.Length;
    public int AdcChannelCount => 1;
    public string Identify() => "GENERIC,RELAY-8,SIM0003,1.0";
    public bool Ping() => true;

    public void SetSwitch(int relay, bool closed) => nest.Relays[relay] = closed;
    public bool ReadSwitch(int relay) => nest.Relays[relay];

    /// <summary>Channel 0 sees whichever rail's relay is closed, through a 10-bit ADC with a 5 V reference.</summary>
    public double ReadVolts(int channel)
    {
        var device = nest.Device;
        if (channel != 0 || device is null || !device.Powered) return 0;
        double volts = nest.Relays[Rail1V8Switch] ? device.Rail1V8 : nest.Relays[Rail3V3Switch] ? device.Rail3V3 : 0;
        int counts = Math.Clamp((int)Math.Round(volts / AdcReferenceVolts * AdcCounts), 0, AdcCounts - 1);
        return counts * AdcReferenceVolts / AdcCounts;
    }
}

public class SimulatedProgrammer : IProgrammer
{
    readonly SimulatedNest nest;
    readonly Func<string> targetFirmware;
    readonly int flashMilliseconds;

    public SimulatedProgrammer(SimulatedNest nest, Func<string> targetFirmware, int flashMilliseconds)
    {
        this.nest = nest;
        this.targetFirmware = targetFirmware;
        this.flashMilliseconds = flashMilliseconds;
    }

    public bool Program(int imageNumber, int timeoutMs)
    {
        if (flashMilliseconds > timeoutMs) return false;
        Thread.Sleep(flashMilliseconds);
        return nest.Device?.Flash(targetFirmware()) ?? false;
    }
}

public class SimulatedNetworkAnalyzer : INetworkAnalyzer
{
    readonly SimulatedNest nest;

    public SimulatedNetworkAnalyzer(SimulatedNest nest) => this.nest = nest;

    public string Identify() => "GENERIC,VNA-8G,SIM0002,1.0";

    public double[] SweepS21(double startHz, double stopHz, int points)
    {
        var trace = new double[points];
        for (int i = 0; i < points; i++)
        {
            double hz = startHz + (stopHz - startHz) * i / (points - 1);
            trace[i] = nest.Device?.S21Db(hz) ?? -90;
        }
        return trace;
    }
}

/// <summary>Serial port to the simulated device. Replies come back on a thread-pool thread, like a real port's receive event.</summary>
public class SimulatedSerialLink : ISerialLink
{
    readonly SimulatedNest nest;
    readonly int replyDelayMilliseconds;

    public SimulatedSerialLink(SimulatedNest nest, int replyDelayMilliseconds)
    {
        this.nest = nest;
        this.replyDelayMilliseconds = replyDelayMilliseconds;
    }

    public bool IsOpen { get; private set; }
    public event Action<string>? DataReceived;

    public void Open() => IsOpen = true;
    public void Close() => IsOpen = false;

    public void WriteLine(string line)
    {
        if (!IsOpen) throw new InvalidOperationException("Port is closed.");
        var device = nest.Device;
        Task.Run(async () =>
        {
            await Task.Delay(replyDelayMilliseconds);
            string? reply = device?.HandleLine(line);
            if (reply is not null && IsOpen) DataReceived?.Invoke(reply + "\r\n");
        });
    }
}

/// <summary>
/// Sits in front of a real power supply when the device is still simulated: the real supply does
/// the switching and measuring, and the simulated device is told when it has power.
/// </summary>
public class NestLinkedPowerSupply : IPowerSupply, ILiveSupply, IDisposable
{
    readonly IPowerSupply inner;
    readonly SimulatedNest nest;

    public NestLinkedPowerSupply(IPowerSupply inner, SimulatedNest nest)
    {
        this.inner = inner;
        this.nest = nest;
    }

    public string Identify() => inner.Identify();
    public void SetVoltage(double volts) => inner.SetVoltage(volts);
    public double MeasureCurrentMa() => inner.MeasureCurrentMa();

    public void Stream(int frameMilliseconds, Action<LiveFrame> onFrame, CancellationToken cancellationToken)
    {
        if (inner is not ILiveSupply live) throw new InvalidOperationException("This supply has no live view.");
        live.Stream(frameMilliseconds, onFrame, cancellationToken);
    }

    public void SetOutput(bool on)
    {
        inner.SetOutput(on);
        nest.SupplyOn = on;
        if (nest.Device is not null) nest.Device.Powered = on;
    }

    public void Dispose() => (inner as IDisposable)?.Dispose();
}

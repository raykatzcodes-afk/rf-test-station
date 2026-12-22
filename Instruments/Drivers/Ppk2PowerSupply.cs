using System.Globalization;
using System.Text;
using Instruments.Interfaces;
using Instruments.Transport;

namespace Instruments.Drivers;

/// <summary>
/// Nordic Power Profiler Kit II used as the slot's power supply, in source meter mode: it supplies
/// 0.8 to 5.0 V to the device and measures the current it draws.
///
/// The protocol is the one used by Nordic's open-source desktop app: one-byte opcodes with
/// arguments, a text block of calibration values on request, and while measuring a stream of
/// 4-byte little-endian samples (14-bit ADC value, 3-bit range, 8 logic bits).
/// </summary>
public sealed class Ppk2PowerSupply : IPowerSupply, ILiveSupply, IDisposable
{
    const byte AverageStart = 0x06;
    const byte AverageStop = 0x07;
    const byte DeviceRunningSet = 0x0C;
    const byte RegulatorSet = 0x0D;
    const byte SetPowerMode = 0x11;
    const byte GetMetaData = 0x19;
    const byte SourceMeterMode = 0x02;

    public const int MinMillivolts = 800;
    public const int MaxMillivolts = 5000;
    const int Ranges = 5;
    const int CommandGapInMilliseconds = 50;
    /// <summary>Volts per ADC count before the range's shunt resistor is applied.</summary>
    const double AdcMultiplier = 1.8 / 163840;

    readonly ISerialTransport transport;
    readonly object gate = new();
    readonly int measureMilliseconds;
    bool configured;
    int millivolts = 3300;

    // Calibration read from the device; these defaults are what an uncalibrated unit uses.
    readonly double[] r = { 1031.64, 101.65, 10.15, 0.94, 0.043 };
    readonly double[] gs = { 1, 1, 1, 1, 1 };
    readonly double[] gi = { 1, 1, 1, 1, 1 };
    readonly double[] o = { 0, 0, 0, 0, 0 };
    readonly double[] s = { 0, 0, 0, 0, 0 };
    readonly double[] i = { 0, 0, 0, 0, 0 };
    readonly double[] ug = { 1, 1, 1, 1, 1 };
    string hardware = "?";
    string calibrated = "?";

    /// <param name="measureMilliseconds">How long one current measurement averages over.</param>
    public Ppk2PowerSupply(ISerialTransport transport, int measureMilliseconds = 200)
    {
        this.transport = transport;
        this.measureMilliseconds = measureMilliseconds;
    }

    public string Identify()
    {
        lock (gate)
        {
            EnsureConfigured();
            return $"Nordic Semiconductor,PPK2,HW {hardware},calibrated {calibrated}";
        }
    }

    public void SetVoltage(double volts)
    {
        int requested = (int)Math.Round(volts * 1000);
        if (requested < MinMillivolts || requested > MaxMillivolts)
            throw new ArgumentOutOfRangeException(nameof(volts), "The PPK2 supplies 0.8 to 5.0 V.");
        lock (gate)
        {
            EnsureConfigured();
            millivolts = requested;
            Send(RegulatorCommand(millivolts));
        }
    }

    public void SetOutput(bool on)
    {
        lock (gate)
        {
            EnsureConfigured();
            if (on) Send(RegulatorCommand(millivolts));
            Send(DeviceRunningSet, (byte)(on ? 1 : 0));
        }
    }

    public double MeasureCurrentMa()
    {
        lock (gate)
        {
            EnsureConfigured();
            // Start from an empty pipe so the first byte read is the first byte of a sample. Read it empty:
            // purging the COM buffer instead stalls the kit's stream (seen on a real unit).
            Drain();
            Send(AverageStart);

            var samples = new List<double>(measureMilliseconds * 100);
            var buffer = new byte[65536];
            var pending = new byte[4];
            int pendingCount = 0;
            var stopAt = DateTime.UtcNow.AddMilliseconds(measureMilliseconds);
            try
            {
                while (DateTime.UtcNow < stopAt)
                {
                    int read = transport.Read(buffer, 100);
                    for (int n = 0; n < read; n++)
                    {
                        pending[pendingCount++] = buffer[n];
                        if (pendingCount < 4) continue;
                        pendingCount = 0;
                        samples.Add(SampleToAmps(BitConverter.ToUInt32(pending, 0)));
                    }
                }
            }
            finally
            {
                Send(AverageStop);
                Drain();
            }

            if (samples.Count == 0)
                throw new InstrumentException($"PPK2 on {transport.Name} sent no samples. Check the port and the cable.");
            // The first samples after a start carry the range-switch transient; leave them out.
            int skip = samples.Count / 10;
            return samples.Skip(skip).Average() * 1000;
        }
    }

    /// <summary>
    /// Streams current and the logic port. The kit samples both together: the top byte of each
    /// sample is D7..D0. A line reads 1 or 0 against the voltage on the logic port's own VCC pin.
    /// </summary>
    public void Stream(int frameMilliseconds, Action<LiveFrame> onFrame, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            EnsureConfigured();
            Drain();
            var builder = new LiveFrameBuilder(frameMilliseconds * (ILiveSupply.SamplesPerSecond / 1000));
            var buffer = new byte[65536];
            var pending = new byte[4];
            int pendingCount = 0;
            var lastData = DateTime.UtcNow;
            Send(AverageStart);
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    int read = transport.Read(buffer, 100);
                    if (read > 0) lastData = DateTime.UtcNow;
                    else if (DateTime.UtcNow - lastData > TimeSpan.FromSeconds(2))
                        throw new InstrumentException($"PPK2 on {transport.Name} stopped sending samples. Check the cable.");
                    for (int n = 0; n < read; n++)
                    {
                        pending[pendingCount++] = buffer[n];
                        if (pendingCount < 4) continue;
                        pendingCount = 0;
                        uint sample = BitConverter.ToUInt32(pending, 0);
                        if (builder.Add(SampleToAmps(sample) * 1000, (byte)(sample >> 24)) is { } frame) onFrame(frame);
                    }
                }
            }
            finally
            {
                if (transport.IsOpen)
                {
                    Send(AverageStop);
                    Drain();
                }
            }
        }
    }

    /// <summary>One raw sample to amps, with the device's calibration for the range it was taken in.</summary>
    public double SampleToAmps(uint sample)
    {
        int range = (int)Math.Min((sample >> 14) & 0x7, Ranges - 1);
        double adc = (sample & 0x3FFF) * 4;
        double withoutGain = (adc - o[range]) * (AdcMultiplier / r[range]);
        return ug[range] * (withoutGain * (gs[range] * withoutGain + gi[range]) + (s[range] * (millivolts / 1000.0) + i[range]));
    }

    /// <summary>
    /// REGULATOR_SET takes the voltage as two bytes: the device counts from 800 mV with a fixed
    /// offset, 256 steps per increment of the first byte.
    /// </summary>
    public static byte[] RegulatorCommand(int millivolts)
    {
        int steps = Math.Clamp(millivolts, MinMillivolts, MaxMillivolts) - MinMillivolts + 32;
        return new[] { RegulatorSet, (byte)(3 + steps / 256), (byte)(steps % 256) };
    }

    void EnsureConfigured()
    {
        if (configured && transport.IsOpen) return;
        configured = false;
        transport.Open();
        // A unit left measuring by a crashed program is still streaming: stop it and empty the pipe first.
        Send(AverageStop);
        Drain();

        string metadata = "";
        for (int attempt = 0; attempt < 3 && metadata.Length == 0; attempt++)
        {
            Send(GetMetaData);
            metadata = ReadMetadata();
        }
        if (metadata.Length == 0)
        {
            transport.Close();
            throw new InstrumentException($"No PPK2 answered on {transport.Name}. Check the port, and that the kit's power switch is on.");
        }
        ParseMetadata(metadata);
        Send(SetPowerMode, SourceMeterMode);
        Send(RegulatorCommand(millivolts));
        configured = true;
    }

    /// <summary>
    /// Writes one command, then waits. The kit reads one command per USB packet and silently drops
    /// commands that arrive back to back (seen on a real unit: no gap, no samples).
    /// </summary>
    void Send(params byte[] command)
    {
        transport.Write(command);
        Thread.Sleep(CommandGapInMilliseconds);
    }

    /// <returns>The metadata text, or "" when none arrived.</returns>
    string ReadMetadata()
    {
        var text = new StringBuilder();
        var buffer = new byte[1024];
        var giveUpAt = DateTime.UtcNow.AddMilliseconds(700);
        while (DateTime.UtcNow < giveUpAt)
        {
            int read = transport.Read(buffer, 100);
            text.Append(Encoding.ASCII.GetString(buffer, 0, read));
            if (text.ToString().Contains("END")) return text.ToString();
        }
        return "";
    }

    /// <summary>Metadata is lines of "Key: value": R0..R4, GS0.., GI0.., O0.., S0.., I0.., UG0.., HW, Calibrated, ending with END.</summary>
    void ParseMetadata(string metadata)
    {
        var tables = new Dictionary<string, double[]> { ["R"] = r, ["GS"] = gs, ["GI"] = gi, ["O"] = o, ["S"] = s, ["I"] = i, ["UG"] = ug };
        foreach (string line in metadata.Split('\n'))
        {
            string[] pair = line.Trim().Split(": ", 2);
            if (pair.Length != 2) continue;
            string key = pair[0], value = pair[1].Trim();
            if (key == "HW") hardware = value;
            else if (key == "Calibrated") calibrated = value;
            else if (key.Length >= 2 && char.IsDigit(key[^1]) && tables.TryGetValue(key[..^1], out var table))
            {
                int range = key[^1] - '0';
                if (range >= Ranges || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) continue;
                // Some units report a shunt value of 0; keep the default so we never divide by zero.
                if (table == r && number == 0) continue;
                table[range] = number;
            }
        }
    }

    void Drain()
    {
        var buffer = new byte[4096];
        var giveUpAt = DateTime.UtcNow.AddSeconds(1);
        while (transport.Read(buffer, 60) > 0 && DateTime.UtcNow < giveUpAt) { }
    }

    public void Dispose()
    {
        try
        {
            // Never leave the bench powered by a supply nobody is driving.
            if (transport.IsOpen) Send(DeviceRunningSet, 0);
        }
        catch (InstrumentException) { }
        transport.Dispose();
    }
}

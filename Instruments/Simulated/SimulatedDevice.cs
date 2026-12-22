using System.Globalization;
using System.Security.Cryptography;
using Contracts;

namespace Instruments.Simulated;

/// <summary>A defect to build into a simulated device so the line sees failures as well as passes.</summary>
public enum DeviceFault
{
    None,
    /// <summary>Pick a fault at random about one time in five, else none.</summary>
    Random,
    LowRail1V8,
    HighCurrent,
    NoResponse,
    BadFlash,
    FilterDetuned,
    FilterLossy,
    HotSensor,
}

/// <summary>The product's filter limits: target centre, minimum 3 dB bandwidth, maximum insertion loss. Good simulated parts sit inside them.</summary>
public record FilterSpec(double CenterMHz, double BandwidthMHz, double InsertionLossDb);

/// <summary>
/// Stand-in for the product: an RF front-end module with a small controller, two supply rails and a
/// bandpass filter. It answers the serial test commands and shapes what the instruments measure.
/// </summary>
public class SimulatedDevice
{
    readonly Random random;

    public DeviceFault Fault { get; }
    public bool Powered { get; set; }
    public string FirmwareVersion { get; set; }
    public string SerialNumber { get; private set; } = "";
    public byte[] AuthKey { get; private set; } = Array.Empty<byte>();
    public bool ConfigLocked { get; private set; }
    public double Rail1V8 { get; }
    public double Rail3V3 { get; }
    public double CurrentMa { get; }
    public double TemperatureC { get; }
    public double CenterMHz { get; }
    public double BandwidthMHz { get; }
    public double InsertionLossDb { get; }

    public SimulatedDevice(DeviceFault fault, FilterSpec spec, Random? random = null, string firmware = "0.9.0", string serialNumber = "")
    {
        this.random = random ?? Random.Shared;
        if (fault == DeviceFault.Random)
        {
            var faults = new[] { DeviceFault.LowRail1V8, DeviceFault.HighCurrent, DeviceFault.NoResponse, DeviceFault.BadFlash,
                DeviceFault.FilterDetuned, DeviceFault.FilterLossy, DeviceFault.HotSensor };
            fault = this.random.Next(5) == 0 ? faults[this.random.Next(faults.Length)] : DeviceFault.None;
        }
        Fault = fault;
        FirmwareVersion = firmware;
        SerialNumber = serialNumber;
        Rail1V8 = (fault == DeviceFault.LowRail1V8 ? 1.52 : 1.80) + Noise(0.02);
        Rail3V3 = 3.30 + Noise(0.03);
        CurrentMa = (fault == DeviceFault.HighCurrent ? 310 : 120) + Noise(8);
        TemperatureC = (fault == DeviceFault.HotSensor ? 85 : 27) + Noise(2);
        CenterMHz = spec.CenterMHz + (fault == DeviceFault.FilterDetuned ? 0.35 * spec.BandwidthMHz : 0) + Noise(0.01 * spec.BandwidthMHz);
        BandwidthMHz = spec.BandwidthMHz * (1.08 + Noise(0.02));
        InsertionLossDb = spec.InsertionLossDb + (fault == DeviceFault.FilterLossy ? 1.1 : -0.5) + Noise(0.1);
    }

    double Noise(double amplitude) => (random.NextDouble() * 2 - 1) * amplitude;

    /// <summary>What the programmer does: a bad-flash device keeps its old image.</summary>
    public bool Flash(string version)
    {
        if (!Powered || Fault == DeviceFault.BadFlash) return false;
        FirmwareVersion = version;
        return true;
    }

    /// <summary>Through response at one frequency: a 3rd-order bandpass, flat in band and steep outside it.</summary>
    public double S21Db(double hz)
    {
        if (!Powered) return -90;
        double x = (hz / 1e6 - CenterMHz) / (BandwidthMHz / 2);
        return -InsertionLossDb - 10 * Math.Log10(1 + Math.Pow(x, 6)) + Noise(0.03);
    }

    /// <summary>The unit's firmware: takes one request line, gives one reply line, or null when it stays silent.</summary>
    public string? HandleLine(string line)
    {
        if (!Powered || Fault == DeviceFault.NoResponse) return null;
        if (!Packet.TryDecode(line.Trim(), out string opcode, out string payload)) return Refuse("CRC");

        string Reply(string value = "") => Packet.Create(Opcode.ReplyTo(opcode), value);
        switch (opcode)
        {
            case Opcode.ReadFirmware: return Reply(FirmwareVersion);
            case Opcode.ReadSerial: return Reply(SerialNumber);
            case Opcode.ReadTemperature: return Reply(TemperatureC.ToString("F1", CultureInfo.InvariantCulture));
            case Opcode.ReadKeyHash: return Reply(Convert.ToHexString(SHA256.HashData(AuthKey)));
            case Opcode.WriteSerial or Opcode.CreateKey when ConfigLocked: return Refuse("LOCKED");
            case Opcode.WriteSerial when payload == "": return Refuse("EMPTY");
            case Opcode.WriteSerial:
                SerialNumber = payload;
                return Reply();
            case Opcode.CreateKey:
                AuthKey = new byte[16];
                random.NextBytes(AuthKey);
                return Reply(Convert.ToHexString(AuthKey));
            case Opcode.LockConfig:
                ConfigLocked = true;
                return Reply();
            default: return Refuse("UNKNOWN");
        }
    }

    static string Refuse(string why) => Packet.Create(Opcode.Refused, why);
}

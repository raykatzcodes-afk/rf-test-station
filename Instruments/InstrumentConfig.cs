namespace Instruments;

/// <summary>Driver names stored in the slot_instrument table.</summary>
public static class InstrumentDrivers
{
    public const string Simulated = "Simulated";
    /// <summary>Nordic Power Profiler Kit II as the power supply.</summary>
    public const string Ppk2 = "PPK2";
    /// <summary>Raspberry Pi Pico W, real or emulated, as the fixture's switches and voltmeter.</summary>
    public const string PicoW = "PicoW";

    /// <summary>The drivers each kind of instrument can use. Kinds not listed are simulated only.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ForDevice = new Dictionary<string, string[]>
    {
        [InstrumentDevices.PowerSupply] = new[] { Simulated, Ppk2 },
        [InstrumentDevices.FixtureIo] = new[] { Simulated, PicoW },
    };

    public static string[] For(string device) => ForDevice.GetValueOrDefault(device, new[] { Simulated });
}

/// <summary>Instrument kinds, as named in the device column of slot_instrument.</summary>
public static class InstrumentDevices
{
    public const string PowerSupply = "PowerSupply";
    /// <summary>The fixture's switches and voltage measurement (a relay/ADC board, or a Pico W).</summary>
    public const string FixtureIo = "FixtureIo";
    public const string Programmer = "Programmer";
    public const string NetworkAnalyzer = "NetworkAnalyzer";
    public const string Device = "Device";

    public static readonly string[] All = { PowerSupply, FixtureIo, Programmer, NetworkAnalyzer, Device };
}

/// <summary>Which driver one of a slot's instruments uses, and where it is.</summary>
/// <param name="Address">A COM port ("COM3"), or host:port for an instrument on the network ("pico:5555"). Empty when simulated.</param>
public record InstrumentConfig(string Device, string Driver, string Address);

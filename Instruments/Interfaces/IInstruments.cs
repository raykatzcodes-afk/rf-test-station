namespace Instruments.Interfaces;

/// <summary>Bench power supply that feeds the device under test.</summary>
public interface IPowerSupply
{
    /// <summary>Answer to *IDN?: maker, model, serial, firmware.</summary>
    string Identify();
    /// <summary>Sets the output voltage. Takes effect at once if the output is on.</summary>
    void SetVoltage(double volts);
    void SetOutput(bool on);
    /// <summary>Current drawn by the device, in mA.</summary>
    double MeasureCurrentMa();
}

/// <summary>
/// The fixture's I/O: switches that route test points to the measurement channel, and a voltmeter.
/// A relay board with an ADC, or a microcontroller board.
/// </summary>
public interface IFixtureIo
{
    int SwitchCount { get; }
    int AdcChannelCount { get; }
    string Identify();
    bool Ping();
    void SetSwitch(int relay, bool closed);
    /// <summary>The switch's state: read back where the hardware can, else the state last commanded.</summary>
    bool ReadSwitch(int relay);
    /// <summary>The voltage on a measurement channel.</summary>
    double ReadVolts(int channel);
}

/// <summary>In-circuit programmer that flashes firmware images.</summary>
public interface IProgrammer
{
    bool Program(int imageNumber, int timeoutMs);
}

/// <summary>Vector network analyzer: measures the filter's through response (S21).</summary>
public interface INetworkAnalyzer
{
    string Identify();
    /// <summary>Sweeps start to stop and returns one S21 magnitude in dB per point.</summary>
    double[] SweepS21(double startHz, double stopHz, int points);
}

/// <summary>The device's serial test port. Lines arrive on another thread through <see cref="DataReceived"/>.</summary>
public interface ISerialLink
{
    bool IsOpen { get; }
    void Open();
    void Close();
    void WriteLine(string line);
    event Action<string>? DataReceived;
}

/// <summary>Everything wired to one test slot.</summary>
public interface ISlotInstruments
{
    int SlotNumber { get; }
    IPowerSupply PowerSupply { get; }
    IFixtureIo FixtureIo { get; }
    IProgrammer Programmer { get; }
    INetworkAnalyzer NetworkAnalyzer { get; }
    ISerialLink DevicePort { get; }
    /// <summary>Checks that each instrument answers before a device is powered.</summary>
    bool CheckInstruments();
    /// <summary>
    /// False when a real supply is running with a simulated device: its current reading is of whatever
    /// is on the bench (perhaps nothing), so it can be logged but can't pass or fail the device.
    /// </summary>
    bool SupplyMeasuresDevice { get; }
    /// <summary>The same for the fixture's voltage readings.</summary>
    bool FixtureMeasuresDevice { get; }
    /// <summary>One line per instrument from the last self-test: what answered, or why it didn't.</summary>
    string InstrumentReport { get; }
    /// <summary>Raw traffic (Tx/Rx lines) for the slot's console window.</summary>
    void LogTraffic(string text);
    string TrafficLog { get; }
}

/// <summary>All the station's slots, indexed by slot number (1-based key).</summary>
public interface ISlotRack
{
    IReadOnlyDictionary<int, ISlotInstruments> BySlot { get; }
    /// <summary>Closes a slot's instruments and builds them again from the current setup.</summary>
    void Rebuild(int slotNumber);
}

/// <summary>Only on simulated fixtures: puts a fresh simulated device in the slot.</summary>
public interface ISimulatedFixture
{
    /// <param name="boardTested">True for a unit that already passed board test (flashed, has a serial number).</param>
    void InsertDevice(Simulated.DeviceFault fault, Simulated.FilterSpec spec, bool boardTested);
}

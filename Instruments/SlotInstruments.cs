using System.Text;
using Instruments.Drivers;
using Instruments.Interfaces;
using Instruments.Simulated;
using Instruments.Transport;

namespace Instruments;

/// <summary>
/// One slot's instruments, built from its setup. The power supply
/// (Nordic PPK2) and the fixture I/O (Pico W) can be real hardware; the programmer, network analyzer
/// and the device itself are simulated, so a bench with only those two still runs whole sequences.
/// </summary>
public class SlotInstruments : ISlotInstruments, ISimulatedFixture, IDisposable
{
    readonly SimulatedNest nest = new();
    readonly StringBuilder console = new();
    readonly Random? random;
    readonly Func<string> targetFirmware;

    public SlotInstruments(int slotNumber, Func<string> targetFirmware, int flashMilliseconds = 1500, int replyDelayMilliseconds = 40,
        Random? random = null, IEnumerable<InstrumentConfig>? map = null, Func<string, ISerialTransport>? openPort = null)
    {
        SlotNumber = slotNumber;
        this.random = random;
        this.targetFirmware = targetFirmware;
        openPort ??= Transports.ForAddress;
        var configs = (map ?? Array.Empty<InstrumentConfig>()).ToDictionary(c => c.Device, StringComparer.OrdinalIgnoreCase);
        InstrumentConfig ConfigFor(string device) => configs.GetValueOrDefault(device) ?? new InstrumentConfig(device, InstrumentDrivers.Simulated, "");

        var supply = ConfigFor(InstrumentDevices.PowerSupply);
        PowerSupply = supply.Driver switch
        {
            InstrumentDrivers.Ppk2 => new NestLinkedPowerSupply(new Ppk2PowerSupply(openPort(supply.Address)), nest),
            InstrumentDrivers.Simulated => new ScpiPowerSupply(new SimulatedScpiSupply(nest).Query),
            _ => throw new ArgumentException($"Slot {slotNumber}: unknown power supply driver '{supply.Driver}'."),
        };

        var fixture = ConfigFor(InstrumentDevices.FixtureIo);
        FixtureIo = fixture.Driver switch
        {
            InstrumentDrivers.PicoW => new NestLinkedPico(new PicoFixtureIo(openPort(fixture.Address)), nest),
            InstrumentDrivers.Simulated => new SimulatedFixtureIo(nest),
            _ => throw new ArgumentException($"Slot {slotNumber}: unknown fixture I/O driver '{fixture.Driver}'."),
        };

        Programmer = new SimulatedProgrammer(nest, targetFirmware, flashMilliseconds);
        NetworkAnalyzer = new SimulatedNetworkAnalyzer(nest);
        DevicePort = new SimulatedSerialLink(nest, replyDelayMilliseconds);
    }

    public int SlotNumber { get; }
    public IPowerSupply PowerSupply { get; }
    public IFixtureIo FixtureIo { get; }
    public IProgrammer Programmer { get; }
    public INetworkAnalyzer NetworkAnalyzer { get; }
    public ISerialLink DevicePort { get; }
    public string InstrumentReport { get; private set; } = "";
    public bool SupplyMeasuresDevice => PowerSupply is not NestLinkedPowerSupply;
    public bool FixtureMeasuresDevice => FixtureIo is not NestLinkedPico pico || pico.IsEmulated;

    /// <summary>The device now in the nest (simulation only).</summary>
    public SimulatedDevice? Device => nest.Device;

    public void InsertDevice(DeviceFault fault, FilterSpec spec, bool boardTested)
    {
        if (!boardTested)
        {
            nest.Device = new SimulatedDevice(fault, spec, random);
        }
        else
        {
            // End-of-line units arrive already flashed and serialised by board test. Reuse the unit that
            // just passed board test in this slot if there is one, else make up one that did.
            var previous = nest.Device;
            string serial = previous is { ConfigLocked: false, SerialNumber.Length: > 0 }
                ? previous.SerialNumber
                : "PRE" + (random ?? Random.Shared).Next(100000, 999999);
            nest.Device = new SimulatedDevice(fault, spec, random, targetFirmware(), serial);
        }
        nest.Device.Powered = nest.SupplyOn;
    }

    public bool CheckInstruments()
    {
        var report = new StringBuilder();
        bool allGood = true;
        void Check(string name, Func<string> identify)
        {
            try
            {
                string answer = identify();
                if (answer.Length == 0) throw new InstrumentException("empty answer");
                report.AppendLine($"   {name}: {answer}");
            }
            catch (Exception ex) when (ex is InstrumentException or InvalidOperationException or IOException)
            {
                allGood = false;
                report.AppendLine($"   {name}: NO ANSWER ({ex.Message})");
            }
        }

        Check("Power supply", PowerSupply.Identify);
        Check("Fixture I/O", FixtureIo.Identify);
        Check("Network analyzer", NetworkAnalyzer.Identify);
        InstrumentReport = report.ToString().TrimEnd();
        return allGood;
    }

    public void LogTraffic(string text)
    {
        lock (console)
        {
            console.AppendLine(text.TrimEnd());
            if (console.Length > 20000) console.Remove(0, console.Length - 15000);
        }
    }

    public string TrafficLog
    {
        get { lock (console) return console.ToString(); }
    }

    public void Dispose()
    {
        (PowerSupply as IDisposable)?.Dispose();
        (FixtureIo as IDisposable)?.Dispose();
    }
}

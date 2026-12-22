using System.Text;
using Contracts;
using GenericTester.Testing;
using Instruments;
using Instruments.Drivers;
using Instruments.Interfaces;
using Instruments.Simulated;
using Instruments.Transport;

namespace GenericTester.Tests;

/// <summary>
/// The real-hardware drivers, run against fakes that speak each instrument's protocol:
/// a PPK2 and a Pico W fixture controller, each at the far end of a fake cable.
/// </summary>
public class HardwareDriverTests
{
    /// <summary>The far end of the serial cable: a PPK2 that answers metadata requests and streams samples while measuring.</summary>
    sealed class FakePpk2 : ISerialTransport
    {
        readonly Queue<byte[]> toHost = new();
        bool streaming;
        public List<byte[]> Commands { get; } = new();
        public bool Silent { get; set; }
        public bool Present { get; set; } = true;
        public bool OutputOn { get; private set; }
        public string Metadata { get; set; } = "Calibrated: 0\nR0: 1031.64\nR1: 101.65\nR2: 10.15\nR3: 0.94\nR4: 0.043\nGS0: 1\nGI0: 1\nO0: 0\nVDD: 3000\nHW: 46355\nIA: 56\nEND";
        /// <summary>Raw 14-bit ADC value and range of every sample the fake sends.</summary>
        public (uint Adc, uint Range) Sample { get; set; } = (117, 4);

        /// <summary>Logic port bits of the n-th sample.</summary>
        public Func<int, byte> Logic { get; set; } = _ => 0;
        int sampleNumber;

        public string Name => "FAKE1";
        public bool IsOpen { get; private set; }
        public void Open() => IsOpen = Present ? true : throw new InstrumentException("Could not open FAKE1: no such port");
        public void Close() => IsOpen = false;
        public void Dispose() => Close();

        public void Write(byte[] data)
        {
            Commands.Add(data);
            if (Silent) return;
            switch (data[0])
            {
                case 0x19: toHost.Enqueue(Encoding.ASCII.GetBytes(Metadata)); break;
                case 0x06: streaming = true; break;
                case 0x07: streaming = false; break;
                case 0x0C: OutputOn = data[1] == 1; break;
            }
        }

        public int Read(byte[] buffer, int timeoutMs)
        {
            if (toHost.Count > 0)
            {
                byte[] next = toHost.Dequeue();
                next.CopyTo(buffer, 0);
                return next.Length;
            }
            if (!streaming)
            {
                Thread.Sleep(Math.Min(timeoutMs, 5));
                return 0;
            }
            Thread.Sleep(1);
            uint raw = Sample.Adc | (Sample.Range << 14);
            // 101 samples and one odd byte left over would misalign a careless reader; send whole samples in odd-sized reads.
            int count = 100 * 4;
            for (int n = 0; n < count; n += 4) BitConverter.GetBytes(raw | ((uint)Logic(sampleNumber++) << 24)).CopyTo(buffer, n);
            return count;
        }
    }

    [Theory]
    [InlineData(800, 3, 32)]      // lowest voltage: the documented base bytes
    [InlineData(3300, 12, 228)]
    [InlineData(5000, 19, 136)]
    [InlineData(100, 3, 32)]      // below range clamps to 800 mV
    public void Ppk2_voltage_command_bytes(int millivolts, byte first, byte second)
    {
        Assert.Equal(new byte[] { 0x0D, first, second }, Ppk2PowerSupply.RegulatorCommand(millivolts));
    }

    [Fact]
    public void Ppk2_identifies_from_its_metadata_and_enters_source_meter_mode()
    {
        var fake = new FakePpk2();
        using var supply = new Ppk2PowerSupply(fake, measureMilliseconds: 30);

        Assert.Equal("Nordic Semiconductor,PPK2,HW 46355,calibrated 0", supply.Identify());
        Assert.Contains(fake.Commands, c => c.SequenceEqual(new byte[] { 0x11, 0x02 }));
        Assert.All(fake.Commands, c => Assert.InRange(c.Length, 1, 3));   // one command per write, never glued together
    }

    [Fact]
    public void Ppk2_output_on_sets_the_voltage_first_then_switches_and_off_switches_off()
    {
        var fake = new FakePpk2();
        using var supply = new Ppk2PowerSupply(fake, measureMilliseconds: 30);
        supply.SetVoltage(1.8);
        fake.Commands.Clear();

        supply.SetOutput(true);
        // 1800 mV: 1800 - 800 + 32 = 1032 steps = 4 * 256 + 8, so bytes 3 + 4 and 8
        Assert.Equal(new[] { "0D0708", "0C01" }, fake.Commands.Select(Convert.ToHexString));
        Assert.True(fake.OutputOn);

        supply.SetOutput(false);
        Assert.False(fake.OutputOn);
    }

    [Fact]
    public void Ppk2_refuses_a_voltage_it_cannot_supply()
    {
        using var supply = new Ppk2PowerSupply(new FakePpk2());
        Assert.Throws<ArgumentOutOfRangeException>(() => supply.SetVoltage(5.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => supply.SetVoltage(0.3));
    }

    [Fact]
    public void Ppk2_converts_samples_to_current_with_the_range_resistor()
    {
        // Range 3 (0.94 ohm shunt), ADC 214: 214 * 4 counts * (1.8 / 163840) V / 0.94 ohm = 10.004 mA,
        // then the default gain terms (x * (x + 1)) make it 10.10 mA.
        var fake = new FakePpk2 { Sample = (214, 3) };
        using var supply = new Ppk2PowerSupply(fake, measureMilliseconds: 30);
        Assert.Equal(10.10, supply.MeasureCurrentMa(), 2);
        Assert.Equal(new byte[] { 0x07 }, fake.Commands.Last());   // measuring is always stopped afterwards
    }

    [Fact]
    public void Ppk2_uses_the_calibration_the_device_reports()
    {
        var fake = new FakePpk2 { Sample = (214, 3) };
        fake.Metadata = fake.Metadata.Replace("R3: 0.94", "R3: 1.88");   // twice the shunt = half the current
        using var supply = new Ppk2PowerSupply(fake, measureMilliseconds: 30);
        Assert.Equal(5.03, supply.MeasureCurrentMa(), 2);
    }

    [Fact]
    public void Ppk2_streams_current_and_logic_lines_until_cancelled()
    {
        // D0 always high, D2 changing on every sample, D7 high for the second half of each 1000-sample frame
        var fake = new FakePpk2 { Sample = (214, 3), Logic = n => (byte)(1 | (n % 2 << 2) | (n % 1000 >= 500 ? 0x80 : 0)) };
        using var supply = new Ppk2PowerSupply(fake);
        using var stop = new CancellationTokenSource();
        var frames = new List<LiveFrame>();
        supply.Stream(10, frame => { frames.Add(frame); if (frames.Count == 3) stop.Cancel(); }, stop.Token);

        var last = frames[2];
        Assert.Equal(1000, last.Samples);
        Assert.Equal(10.10, last.AverageMa, 2);
        Assert.Equal((100.0, 0), (last.Lines[0].HighPercent, last.Lines[0].Edges));
        Assert.Equal((50.0, 1000), (last.Lines[2].HighPercent, last.Lines[2].Edges));   // the edge between frames counts too
        Assert.Equal(new string('x', 200), last.Lines[2].Trace);
        Assert.Equal(new string('0', 100) + new string('1', 100), last.Lines[7].Trace);
        Assert.Equal((0.0, 0), (last.Lines[4].HighPercent, last.Lines[4].Edges));
        Assert.Equal(new byte[] { 0x07 }, fake.Commands.Last());
        Assert.Equal(10.10, supply.MeasureCurrentMa(), 2);   // single measurements work again afterwards
    }

    [Fact]
    public void Noise_is_the_rms_jitter_and_ignores_the_steady_current()
    {
        // 100 mA with 0.2 uA of jitter either way: the noise is 0.2 uA, whatever the current is
        var builder = new LiveFrameBuilder(1000);
        LiveFrame? frame = null;
        for (int n = 0; n < 1000; n++) frame = builder.Add(100 + (n % 2 == 0 ? 0.0002 : -0.0002), 0);
        Assert.Equal(100, frame!.AverageMa, 6);
        Assert.Equal(0.0002, frame.NoiseMa, 9);

        for (int n = 0; n < 1000; n++) frame = builder.Add(5, 0);
        Assert.Equal(0, frame!.NoiseMa, 9);   // each frame starts afresh
    }

    [Fact]
    public void Ppk2_that_does_not_answer_gives_a_clear_error()
    {
        using var supply = new Ppk2PowerSupply(new FakePpk2 { Silent = true });
        var error = Assert.Throws<InstrumentException>(() => supply.Identify());
        Assert.Contains("No PPK2 answered on FAKE1", error.Message);
    }

    [Fact]
    public void Pico_switches_lines_and_reads_voltages()
    {
        var board = new FakePico();
        using var io = new PicoFixtureIo(board);

        Assert.Equal("GenericTester fixture,Pico W,fw 1.0,emulated", io.Identify());
        io.SetSwitch(3, true);
        Assert.True(board.Switches[3]);
        Assert.True(io.ReadSwitch(3));
        io.SetSwitch(3, false);
        Assert.False(io.ReadSwitch(3));

        io.SetEmulatedRail(1, 1.234);
        io.SetSwitch(1, true);
        Assert.Equal(1.234, io.ReadVolts(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => io.SetSwitch(8, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => io.ReadVolts(3));
    }

    [Fact]
    public void Pico_replies_may_arrive_in_pieces_and_after_boot_text()
    {
        using var io = new PicoFixtureIo(new FakePico { BytesPerRead = 3, BootText = "MPY: soft reboot\r\n" });
        Assert.True(io.Ping());
        Assert.False(io.ReadSwitch(5));
    }

    [Fact]
    public void Pico_reconnects_once_when_the_link_drops()
    {
        var board = new FakePico();
        using var io = new PicoFixtureIo(board);
        io.Identify();
        board.DropNextWrite = true;
        io.SetSwitch(2, true);
        Assert.True(board.Switches[2]);
        Assert.Equal(2, board.TimesOpened);
    }

    [Fact]
    public void Pico_errors_say_what_went_wrong()
    {
        using var silent = new PicoFixtureIo(new FakePico { Silent = true });
        Assert.Contains("No Pico fixture controller answered on FAKEPICO", Assert.Throws<InstrumentException>(() => silent.Identify()).Message);

        using var other = new PicoFixtureIo(new FakePico { Identity = "Some other gadget" });
        Assert.Contains("is not a fixture controller", Assert.Throws<InstrumentException>(() => other.Identify()).Message);

        // A real board has no EMU command and must refuse it.
        using var real = new PicoFixtureIo(new FakePico { Identity = "GenericTester fixture,Pico W,fw 1.0,rp2040" });
        Assert.False(real.IsEmulated);
        Assert.Contains("refused 'EMU RAIL 1 1800': unknown command", Assert.Throws<InstrumentException>(() => real.SetEmulatedRail(1, 1.8)).Message);
    }

    [Fact]
    public async Task Pico_driver_works_over_tcp_and_reports_a_closed_port()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        string address = "localhost:" +   // listening on IPv4 only, like the emulator
             ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var board = new FakePico();
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
            while (await reader.ReadLineAsync() is { } line)
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(board.Answer(line) + "\r\n"));
        });

        using (var io = new PicoFixtureIo(Transports.ForAddress(address)))
        {
            Assert.True(io.IsEmulated);
            io.SetSwitch(4, true);
            Assert.True(io.ReadSwitch(4));
        }
        await server.WaitAsync(TimeSpan.FromSeconds(5));
        listener.Stop();

        using var closed = new PicoFixtureIo(Transports.ForAddress(address));
        Assert.Contains("Could not connect to " + address, Assert.Throws<InstrumentException>(() => closed.Identify()).Message);
    }

    [Fact]
    public void An_address_is_a_com_port_or_host_and_port()
    {
        using var serial = Transports.ForAddress("COM3");
        using var network = Transports.ForAddress("pico:5555");
        Assert.IsType<SerialPortTransport>(serial);
        Assert.IsType<TcpTransport>(network);
        Assert.Equal("pico:5555", network.Name);
        foreach (string bad in new[] { "pico:", "pico:x", ":5555", "pico:70000" })
            Assert.Throws<ArgumentException>(() => Transports.ForAddress(bad));
    }

    static readonly InstrumentConfig[] RealMap =
    {
        new(InstrumentDevices.PowerSupply, InstrumentDrivers.Ppk2, "FAKE1"),
        new(InstrumentDevices.FixtureIo, InstrumentDrivers.PicoW, "FAKEPICO"),
    };

    [Fact]
    public void Self_test_names_the_instrument_that_did_not_answer()
    {
        using var nest = new SlotInstruments(1, () => "1.4.2", map: RealMap, openPort: name => name == "FAKE1" ? new FakePpk2 { Present = false } : new FakePico());
        Assert.False(nest.CheckInstruments());
        Assert.Contains("Power supply: NO ANSWER (Could not open FAKE1", nest.InstrumentReport);
        Assert.Contains("Fixture I/O: GenericTester fixture,Pico W", nest.InstrumentReport);
    }

    [Fact]
    public void A_slot_with_no_setup_is_all_simulated_and_an_unknown_driver_is_refused()
    {
        using var simulated = new SlotInstruments(1, () => "1.4.2");
        Assert.True(simulated.CheckInstruments());

        var bad = new[] { new InstrumentConfig(InstrumentDevices.PowerSupply, "Keysight", "COM1") };
        Assert.Throws<ArgumentException>(() => new SlotInstruments(1, () => "1.4.2", map: bad));
    }

    [Fact]
    public void Simulated_board_reads_through_a_10_bit_adc()
    {
        using var nest = new SlotInstruments(1, () => "1.4.2", random: new Random(1));
        nest.InsertDevice(DeviceFault.None, new FilterSpec(5250, 160, 2.0), boardTested: false);
        nest.PowerSupply.SetOutput(true);
        nest.FixtureIo.SetSwitch(SimulatedFixtureIo.Rail1V8Switch, true);

        double volts = nest.FixtureIo.ReadVolts(0);
        Assert.InRange(volts, 1.75, 1.85);
        double counts = volts / 5.0 * 1024;
        Assert.Equal(Math.Round(counts), counts, 9);   // a whole number of ADC counts
    }
}

/// <summary>A whole board test with the real drivers in the loop (on fakes) and the device simulated.</summary>
public class HybridSequenceTests : IDisposable
{
    readonly TestStation station = new();

    public void Dispose() => station.Dispose();

    sealed class StreamingPpk2 : ISerialTransport
    {
        bool streaming; byte[]? metadata;
        public bool OutputOn;
        public bool NothingConnected;
        public string Name => "FAKE1";
        public bool IsOpen { get; private set; }
        public void Open() => IsOpen = true;
        public void Close() => IsOpen = false;
        public void Dispose() => Close();
        public void Write(byte[] data)
        {
            if (data[0] == 0x19) metadata = Encoding.ASCII.GetBytes("Calibrated: 0\nHW: 1\nEND");
            if (data[0] == 0x06) streaming = true;
            if (data[0] == 0x07) streaming = false;
            if (data[0] == 0x0C) OutputOn = data[1] == 1;
        }
        public int Read(byte[] buffer, int timeoutMs)
        {
            if (metadata is not null) { metadata.CopyTo(buffer, 0); int n = metadata.Length; metadata = null; return n; }
            if (!streaming) { Thread.Sleep(2); return 0; }
            Thread.Sleep(1);
            // Range 4, ADC 117 = about 134 mA when on; nothing when the output is off
            uint raw = OutputOn && !NothingConnected ? 117u | (4u << 14) : 0u;
            for (int n = 0; n < 400; n += 4) BitConverter.GetBytes(raw).CopyTo(buffer, n);
            return 400;
        }
    }

    const string RealPico = "GenericTester fixture,Pico W,fw 1.0,rp2040";
    const string EmulatedPico = "GenericTester fixture,Pico W,fw 1.0,emulated";

    [Theory]
    // Emulated Pico: it sees the simulated device's rails, so they are judged. The PPK2's current never is.
    [InlineData(EmulatedPico, DeviceFault.None, Outcome.Passed, "")]
    [InlineData(EmulatedPico, DeviceFault.LowRail1V8, Outcome.Failed, FailureCodes.Rail1V8)]
    // Real Pico with nothing wired to it: the readings are logged and the run goes on.
    [InlineData(RealPico, DeviceFault.None, Outcome.Passed, "")]
    public async Task Board_test_with_a_bare_ppk2_logs_its_current_and_passes_on_the_device(string picoIdentity, DeviceFault fault, Outcome expected, string expectedCode)
    {
        var ppk2 = new StreamingPpk2 { NothingConnected = true };
        var pico = new FakePico { Identity = picoIdentity };
        if (picoIdentity == RealPico) pico.Unwire();
        var map = new[]
        {
            new InstrumentConfig(InstrumentDevices.PowerSupply, InstrumentDrivers.Ppk2, "FAKE1"),
            new InstrumentConfig(InstrumentDevices.FixtureIo, InstrumentDrivers.PicoW, "FAKEPICO"),
        };
        using var nest = new SlotInstruments(1, () => "1.4.2", flashMilliseconds: 5, replyDelayMilliseconds: 1,
            random: new Random(7), map: map, openPort: name => name == "FAKE1" ? ppk2 : pico);

        nest.InsertDevice(fault, new FilterSpec(5250, 160, 2.0), boardTested: false);
        var context = station.Context(nest);
        var verdict = await TestRunner.Run(TestPlans.For(Stage.PCBA), context, station.Log);

        string log = station.Log.ToString();
        Assert.True(verdict == new RunVerdict(expected, expectedCode), log);
        Assert.Contains("Power supply: Nordic Semiconductor,PPK2", log);
        Assert.Contains("Fixture I/O: GenericTester fixture,Pico W", log);
        Assert.Equal(0, context.Readings.CurrentMa!.Value, 3);
        Assert.Equal(picoIdentity == RealPico ? 3 : 1, station.Log.Finished.Count(f => f.Result.Verdict == Verdict.LoggedOnly));
        Assert.Equal(expected == Outcome.Passed ? "TEST0001" : "", context.Readings.SerialNumber);
        Assert.False(ppk2.OutputOn);                 // the real supply and every switch are off after the run
        Assert.DoesNotContain(true, pico.Switches);
    }
}

/// <summary>A Pico W fixture controller at the far end of the cable, answering the protocol in pico/fixture.py.</summary>
sealed class FakePico : ISerialTransport
{
    readonly Queue<byte> toHost = new();
    readonly Dictionary<int, int> rails = new() { [1] = 1800, [2] = 3300 };

    public bool[] Switches { get; } = new bool[8];
    public string Identity { get; set; } = "GenericTester fixture,Pico W,fw 1.0,emulated";
    public string BootText { get; set; } = "";
    public int BytesPerRead { get; set; } = 64;
    public bool Silent { get; set; }
    public bool DropNextWrite { get; set; }
    public int TimesOpened { get; private set; }

    public string Name => "FAKEPICO";
    public bool IsOpen { get; private set; }
    public void Close() => IsOpen = false;
    public void Dispose() => Close();

    public void Open()
    {
        IsOpen = true;
        TimesOpened++;
        toHost.Clear();
        Send(BootText);
    }

    void Send(string text)
    {
        foreach (byte b in Encoding.ASCII.GetBytes(text)) toHost.Enqueue(b);
    }

    public void Write(byte[] data)
    {
        if (DropNextWrite)
        {
            DropNextWrite = false;
            throw new InstrumentException("link lost");
        }
        if (!Silent) Send(Answer(Encoding.ASCII.GetString(data).Trim()) + "\r\n");
    }

    public int Read(byte[] buffer, int timeoutMs)
    {
        int count = 0;
        while (count < BytesPerRead && toHost.Count > 0) buffer[count++] = toHost.Dequeue();
        if (count == 0) Thread.Sleep(Math.Min(timeoutMs, 5));
        return count;
    }

    /// <summary>Nothing connected to the inputs.</summary>
    public void Unwire() => rails.Clear();

    public string Answer(string line)
    {
        string[] p = line.Split(' ');
        bool isEmulated = Identity.EndsWith("emulated", StringComparison.Ordinal);
        switch (p[0])
        {
            case "ID?": return "OK " + Identity;
            case "SW": Switches[int.Parse(p[1])] = p[2] == "1"; return "OK";
            case "SW?": return "OK " + (Switches[int.Parse(p[1])] ? 1 : 0);
            case "ADC?": return "OK " + rails.Where(r => p[1] == "0" && Switches[r.Key]).Select(r => r.Value).FirstOrDefault();
            case "EMU" when isEmulated: rails[int.Parse(p[2])] = int.Parse(p[3]); return "OK";
            default: return "ERR unknown command";
        }
    }
}

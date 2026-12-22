using Contracts;
using GenericTester.Testing;
using Instruments.Interfaces;

namespace GenericTester.Tests;

/// <summary>Asking the unit questions over a line that misbehaves.</summary>
public class UnitPortTests
{
    /// <summary>A port whose answers are scripted: each request gets the next batch of lines.</summary>
    sealed class ScriptedPort(params string[][] answers) : ISlotInstruments, ISerialLink
    {
        public int Asked { get; private set; }
        public bool IsOpen { get; private set; }
        public event Action<string>? DataReceived;
        public void Open() => IsOpen = true;
        public void Close() => IsOpen = false;
        public void WriteLine(string line)
        {
            var batch = Asked < answers.Length ? answers[Asked] : [];
            Asked++;
            foreach (string answer in batch) DataReceived?.Invoke(answer + "\r\n");
        }

        public ISerialLink DevicePort => this;
        public string TrafficLog { get; private set; } = "";
        public void LogTraffic(string text) => TrafficLog += text + "\n";
        public int SlotNumber => 1;
        public string InstrumentReport => "";
        public bool SupplyMeasuresDevice => true;
        public bool FixtureMeasuresDevice => true;
        public bool CheckInstruments() => true;
        public IPowerSupply PowerSupply => throw new NotSupportedException();
        public IFixtureIo FixtureIo => throw new NotSupportedException();
        public IProgrammer Programmer => throw new NotSupportedException();
        public INetworkAnalyzer NetworkAnalyzer => throw new NotSupportedException();
    }

    static readonly RunTimings Quick = new() { Reply = 60, BetweenTries = 1 };
    static readonly string Good = Packet.Create(Opcode.ReplyTo(Opcode.ReadFirmware), "1.4.2");

    static Task<string?> Ask(ScriptedPort port, Predicate<string>? accept = null) => new UnitPort(port, Quick).Ask(Opcode.ReadFirmware, accept: accept);

    [Fact]
    public async Task Boot_text_before_the_answer_is_ignored()
    {
        var port = new ScriptedPort(["booting...", "", Good]);
        Assert.Equal("1.4.2", await Ask(port));
        Assert.Equal(1, port.Asked);
        Assert.False(port.IsOpen);
    }

    [Fact]
    public async Task Silence_a_damaged_packet_and_a_refusal_each_cost_one_try()
    {
        var port = new ScriptedPort([], [Good.Replace("1.4.2", "1.4.3")], [Good]);
        Assert.Equal("1.4.2", await Ask(port));
        Assert.Equal(3, port.Asked);

        Assert.Equal("1.4.2", await Ask(new ScriptedPort([Packet.Create(Opcode.Refused, "BUSY")], [Good])));
    }

    [Fact]
    public async Task It_gives_up_after_three_tries()
    {
        var port = new ScriptedPort();
        Assert.Null(await Ask(port));
        Assert.Equal(3, port.Asked);
    }

    [Fact]
    public async Task An_answer_the_caller_turns_down_is_asked_for_again()
    {
        var port = new ScriptedPort([Good], [Packet.Create("81", "2.0.0")]);
        Assert.Equal("2.0.0", await Ask(port, v => v.StartsWith('2')));
    }
}

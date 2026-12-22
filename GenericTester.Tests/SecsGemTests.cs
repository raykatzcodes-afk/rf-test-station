using SecsGem;

namespace GenericTester.Tests;

public class SecsGemTests
{
    static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    [Fact]
    public void Items_encode_to_the_E5_byte_layout()
    {
        // format byte = format code << 2 | number of length bytes
        Assert.Equal("41024142", Hex(SecsItem.A("AB").Encode()));
        Assert.Equal("B10400000001", Hex(SecsItem.U4(1).Encode()));
        Assert.Equal("A90203E9", Hex(SecsItem.U2(1001).Encode()));
        Assert.Equal("A50107", Hex(SecsItem.U1(7).Encode()));
        Assert.Equal("210180", Hex(SecsItem.B(0x80).Encode()));
        Assert.Equal("250101", Hex(SecsItem.Bool(true).Encode()));
        Assert.Equal("7104FFFFFFFE", Hex(SecsItem.I4(-2).Encode()));
        Assert.Equal("0100", Hex(SecsItem.L().Encode()));
    }

    [Fact]
    public void A_list_length_counts_items_not_bytes()
    {
        var list = SecsItem.L(SecsItem.A("GENERICTESTER"), SecsItem.A("1.0.0"));
        byte[] bytes = list.Encode();
        Assert.Equal(0x01, bytes[0]);
        Assert.Equal(2, bytes[1]);
    }

    [Fact]
    public void A_long_item_uses_two_length_bytes()
    {
        byte[] bytes = SecsItem.A(new string('x', 300)).Encode();
        Assert.Equal(0x42, bytes[0]);
        Assert.Equal(0x01, bytes[1]);
        Assert.Equal(0x2C, bytes[2]);
        Assert.Equal(303, bytes.Length);
    }

    [Fact]
    public void Nested_items_survive_a_round_trip()
    {
        var item = SecsItem.L(SecsItem.U4(12), SecsItem.U4(1001),
            SecsItem.L(SecsItem.L(SecsItem.U4(1001), SecsItem.L(SecsItem.A("GT0000001"), SecsItem.Bool(false), SecsItem.F8(5249.3)))));
        var decoded = SecsItem.Decode(item.Encode());
        Assert.Equal(item.ToSml(), decoded.ToSml());
        Assert.Equal("<L [3] <U4 12> <U4 1001> <L [1] <L [2] <U4 1001> <L [3] <A \"GT0000001\"> <BOOLEAN F> <F8 5249.3>>>>>", decoded.ToSml());
    }

    [Theory]
    [InlineData("")]         // nothing
    [InlineData("41")]       // header without length
    [InlineData("410541")]   // says 5 bytes, has 1
    [InlineData("0102A501")] // list of 2, second item cut off
    [InlineData("40")]       // zero length bytes
    public void Damaged_items_throw_FormatException(string hex)
    {
        Assert.Throws<FormatException>(() => SecsItem.Decode(Convert.FromHexString(hex)));
    }

    [Fact]
    public void Hsms_message_has_length_then_ten_byte_header()
    {
        var message = new HsmsMessage(1, 6, 11, true, HsmsType.Data, 0x01020304, SecsItem.B(0));
        byte[] bytes = message.ToBytes();
        //           length   session W+S6 F11 PT ST system   body
        Assert.Equal("0000000D" + "0001" + "86" + "0B" + "00" + "00" + "01020304" + "210100", Hex(bytes));

        var parsed = HsmsMessage.Parse(bytes.AsSpan(4));
        Assert.Equal("S6F11", parsed.Name);
        Assert.True(parsed.ReplyExpected);
        Assert.Equal(0x01020304u, parsed.SystemBytes);
    }

    [Fact]
    public void A_reply_keeps_the_system_bytes_and_adds_one_to_the_function()
    {
        var reply = new HsmsMessage(1, 1, 13, true, HsmsType.Data, 42).Reply(null);
        Assert.Equal("S1F14", reply.Name);
        Assert.Equal(42u, reply.SystemBytes);
        Assert.False(reply.ReplyExpected);
    }

    [Fact]
    public async Task Equipment_connects_establishes_and_reports_an_event_to_the_host()
    {
        using var host = new GemHost(0); // port 0 = any free port
        host.Start();
        using var equipment = new GemEquipment("127.0.0.1", host.Port, "TESTSTATION", "9.9");

        Assert.True(await equipment.ReportTestCompleted(1, "GT0000001", "EOL", true, "", 600));
        Assert.True(await equipment.SendAlarm(GemEquipment.SelfTestAlarm, true, "self-test failed"));

        var log = host.Log;
        Assert.Equal(new[] { "S1F13", "S6F11", "S5F1" }, log.Select(r => r.Message));
        Assert.All(log.Skip(1), r => Assert.Equal("TESTSTATION", r.Equipment));
        Assert.Contains("<A \"GT0000001\">", log[1].Sml);
    }

    [Fact]
    public async Task Host_answers_an_unknown_message_with_S9F5()
    {
        using var host = new GemHost(0);
        host.Start();
        using var equipment = new GemEquipment("127.0.0.1", host.Port, "TESTSTATION", "9.9");

        var reply = await equipment.Request(7, 19, null);
        Assert.Equal("S9F5", reply?.Name);
    }

    [Fact]
    public async Task Reporting_with_no_host_returns_false_instead_of_throwing()
    {
        int freePort;
        using (var probe = new GemHost(0))
        {
            probe.Start();
            freePort = probe.Port;
        }
        using var equipment = new GemEquipment("127.0.0.1", freePort, "TESTSTATION", "9.9", replyTimeoutMilliseconds: 500);
        Assert.False(await equipment.ReportTestStarted(1, "PCBA"));
    }
}

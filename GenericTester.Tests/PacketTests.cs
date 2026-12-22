using Contracts;

namespace GenericTester.Tests;

public class PacketTests
{
    [Fact]
    public void Crc16_matches_the_published_check_value()
    {
        // CRC-16/CCITT-FALSE of "123456789" is 0x29B1 in every CRC catalogue.
        Assert.Equal("29B1", Packet.Crc16("123456789"));
    }

    [Fact]
    public void Create_lays_out_start_command_length_payload_and_crc()
    {
        string packet = Packet.Create("22", "GT0000001");
        Assert.Equal("$2209GT0000001*" + Packet.Crc16("2209GT0000001"), packet);
    }

    [Theory]
    [InlineData("10", "")]
    [InlineData("22", "GT0000001")]
    [InlineData("31", "00112233445566778899AABBCCDDEEFF")]
    public void A_created_packet_decodes_to_what_went_in(string command, string payload)
    {
        Assert.True(Packet.TryDecode(Packet.Create(command, payload), out string decodedCommand, out string decodedPayload));
        Assert.Equal(command, decodedCommand);
        Assert.Equal(payload, decodedPayload);
    }

    [Fact]
    public void A_changed_character_is_rejected()
    {
        string packet = Packet.Create("22", "GT0000001").Replace("GT0000001", "GT0000002");
        Assert.False(Packet.TryDecode(packet, out _, out _));
    }

    [Fact]
    public void Two_swapped_characters_are_rejected()
    {
        // An additive checksum would miss this; a CRC does not.
        string packet = Packet.Create("22", "GT0000012").Replace("GT0000012", "GT0000021");
        Assert.False(Packet.TryDecode(packet, out _, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("$")]
    [InlineData("hello world")]
    [InlineData("$10ZZ*0000")]
    [InlineData("$1005AB*0000")]
    public void Garbage_is_rejected_without_throwing(string line)
    {
        Assert.False(Packet.TryDecode(line, out _, out _));
    }
}

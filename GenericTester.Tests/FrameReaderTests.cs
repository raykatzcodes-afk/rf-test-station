using SecsGem;

namespace GenericTester.Tests;

/// <summary>TCP delivers bytes, not messages: these feed HsmsMessage.ReadAsync the same bytes cut up in different ways.</summary>
public class FrameReaderTests
{
    static readonly HsmsMessage Hello = new(1, 1, 1, true, HsmsType.Data, 42);
    static readonly HsmsMessage Answer = Hello.Reply(SecsItem.A("AB"));

    [Fact]
    public async Task A_message_that_arrives_whole_is_read()
    {
        AssertSame(Hello, await HsmsMessage.ReadAsync(new Pieces(Hello.ToBytes(), 100)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    public async Task A_message_that_arrives_in_pieces_is_read(int pieceSize)
    {
        AssertSame(Answer, await HsmsMessage.ReadAsync(new Pieces(Answer.ToBytes(), pieceSize)));
    }

    [Fact]
    public async Task Two_messages_stuck_together_come_out_one_at_a_time()
    {
        var stream = new Pieces([.. Hello.ToBytes(), .. Answer.ToBytes()], 100);
        AssertSame(Hello, await HsmsMessage.ReadAsync(stream));
        AssertSame(Answer, await HsmsMessage.ReadAsync(stream));
        Assert.Null(await HsmsMessage.ReadAsync(stream));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(9)]
    public async Task A_connection_that_closes_early_gives_null(int bytesBeforeClosing)
    {
        Assert.Null(await HsmsMessage.ReadAsync(new Pieces(Hello.ToBytes()[..bytesBeforeClosing], 100)));
    }

    [Theory]
    [InlineData("00000009")] // shorter than the 10-byte header
    [InlineData("00100001")] // one byte over MaxLength
    [InlineData("FFFFFFFF")]
    public async Task A_length_that_makes_no_sense_throws_FormatException(string lengthHex)
    {
        await Assert.ThrowsAsync<FormatException>(() => HsmsMessage.ReadAsync(new Pieces(Convert.FromHexString(lengthHex), 100)));
    }

    static void AssertSame(HsmsMessage expected, HsmsMessage? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(Convert.ToHexString(expected.ToBytes()), Convert.ToHexString(actual.ToBytes()));
    }

    /// <summary>A connection that hands over at most <paramref name="pieceSize"/> bytes per read, then closes.</summary>
    sealed class Pieces(byte[] bytes, int pieceSize) : MemoryStream(bytes)
    {
        int readsAfterClosing;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            if (Position == Length && ++readsAfterClosing > 5)
                throw new InvalidOperationException("Still reading after the connection closed. Stop when ReadAsync gives 0.");
            return Read(buffer.Span[..Math.Min(pieceSize, buffer.Length)]);
        }
    }
}

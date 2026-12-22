using System.Buffers.Binary;

namespace SecsGem;

/// <summary>HSMS session types (SEMI E37): 0 carries a SECS-II message, the rest manage the TCP session.</summary>
public enum HsmsType : byte
{
    Data = 0,
    SelectRequest = 1,
    SelectResponse = 2,
    LinktestRequest = 5,
    LinktestResponse = 6,
    SeparateRequest = 9,
}

/// <summary>
/// One HSMS message. On the wire: 4-byte length (header + body, big-endian), then a 10-byte header:
/// session id (2), W-bit + stream (1), function (1), PType (1), SType (1), system bytes (4), then the SECS-II body.
/// System bytes tie a reply to its request.
/// </summary>
public sealed record HsmsMessage(ushort SessionId, byte Stream, byte Function, bool ReplyExpected, HsmsType Type, uint SystemBytes, SecsItem? Body = null)
{
    public const int HeaderLength = 10;
    public const int MaxLength = 1 << 20;

    public string Name => Type == HsmsType.Data ? $"S{Stream}F{Function}" : Type.ToString();

    public static HsmsMessage Control(HsmsType type, uint systemBytes) => new(0xFFFF, 0, 0, false, type, systemBytes);

    public HsmsMessage Reply(SecsItem? body) => new(SessionId, Stream, (byte)(Function + 1), false, HsmsType.Data, SystemBytes, body);

    public byte[] ToBytes()
    {
        byte[] body = Body?.Encode() ?? Array.Empty<byte>();
        var bytes = new byte[4 + HeaderLength + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)(HeaderLength + body.Length));
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), SessionId);
        bytes[6] = (byte)((ReplyExpected ? 0x80 : 0) | (Stream & 0x7F));
        bytes[7] = Function;
        bytes[8] = 0; // PType 0 = SECS-II
        bytes[9] = (byte)Type;
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(10), SystemBytes);
        body.CopyTo(bytes, 14);
        return bytes;
    }

    /// <summary>Parses the header and body (everything after the 4 length bytes).</summary>
    public static HsmsMessage Parse(ReadOnlySpan<byte> headerAndBody)
    {
        if (headerAndBody.Length < HeaderLength) throw new FormatException("HSMS header too short.");
        var body = headerAndBody[HeaderLength..];
        return new HsmsMessage(
            BinaryPrimitives.ReadUInt16BigEndian(headerAndBody),
            (byte)(headerAndBody[2] & 0x7F),
            headerAndBody[3],
            (headerAndBody[2] & 0x80) != 0,
            (HsmsType)headerAndBody[5],
            BinaryPrimitives.ReadUInt32BigEndian(headerAndBody[6..]),
            body.Length > 0 ? SecsItem.Decode(body) : null);
    }

    /// <summary>Reads one whole message from the stream. Null when the other side closed the connection.</summary>
    public static async Task<HsmsMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var lengthBytes = new byte[4];
        if (!await ReadExactAsync(stream, lengthBytes, cancellationToken)) return null;
        uint length = BinaryPrimitives.ReadUInt32BigEndian(lengthBytes);
        if (length < HeaderLength || length > MaxLength) throw new FormatException("Bad HSMS message length " + length + ".");
        var rest = new byte[length];
        if (!await ReadExactAsync(stream, rest, cancellationToken)) return null;
        return Parse(rest);
    }

    static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }
}

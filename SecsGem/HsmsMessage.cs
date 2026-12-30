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
    // public static async Task<HsmsMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    // {
    //     var lengthBytes = new byte[4];
    //     if (!await ReadFrameBytesAsync(stream, lengthBytes, cancellationToken)) return null;
    //     uint length = BinaryPrimitives.ReadUInt32BigEndian(lengthBytes);
    //     if (length < HeaderLength || length > MaxLength) throw new FormatException("Bad HSMS message length " + length + ".");
    //     var rest = new byte[length];
    //     if (!await ReadFrameBytesAsync(stream, rest, cancellationToken)) return null;
    //     return Parse(rest);
    // }

//hsms standard -> big endian 4 byte length 32 bit number for message size
//static because it doesnt belong to an object, it gets everything it needs to create the HSMS message
public static async Task<HsmsMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken= default)
{
    var lengthFromBytes = new byte[4];
    //failure escape for async method
    if (!await ReadFrameBytesAsync(stream,lengthFromBytes,cancellationToken ))
    {
        return null;
    }
    int length = 0;
    foreach(byte b in lengthFromBytes)
    {
        //the or here just touches b's bits and length is updated, no arithmetic
    length = (length << 8)|b;
    }

    //ensure the buffer index is good
    // throw a FormatException if length is below HeaderLength, which is 10, or above MaxLength, about a million
    if(length< HeaderLength || length > MaxLength)
    {
        //fancy string interpolation cause I can
        throw new FormatException($"Bad HSMS message length: {length} Header length: {HeaderLength} MaxLength: {MaxLength} .");
    }
    //frame the rest of the buffer now that we know the length need to check lenght though ^^
    var remainingBuffer = new byte[length];
    if(!await ReadFrameBytesAsync(stream, remainingBuffer, cancellationToken))
    {
        return null;
    }
    //parse te remainder and return because we know its good, b/c indexing and Framing
    return Parse(remainingBuffer);


}





    // static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    // {
    //     int read = 0;
    //     while (read < buffer.Length)
    //     {
    //         int n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);
    //         if (n == 0) return false;
    //         read += n;
    //     }
    //     return true;
    // }

    //we need an async task so we can do work while we wait on network packets
    //need to keep track of where we are in the buffer in the event of computing data before buffer full
    //frame reader controls this and converts streams of random data into "framed packets"
    //we return a bool becausae true means we filled a buffer, false means we closed the connection and nothing is coming
    static async Task<bool> ReadFrameBytesAsync(Stream dataStream, byte[] buffer, CancellationToken cancellationToken)
    {
        //count for buffer index
        var count= 0;
        while (count< buffer.Length)
        {
            //AsMemory wraps your byte array as a Memory, which is a view onto part of it without copying anything.
            //Read Async -> hand it a slice of memory and a cancellation token, it waits for some bytes to arrive, 
            //copies up to that many in, and returns how many it actually got
            int n = await dataStream.ReadAsync(buffer.AsMemory(count), cancellationToken);
            if(n ==0) 
            {
                return false;
            }
            //add n to count because its the offset, once offset == buffer length its full and return
            count += n;
           

        } 
         return true;
    }
}
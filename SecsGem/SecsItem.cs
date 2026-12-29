using System.Buffers.Binary;
using System.Text;

namespace SecsGem;



/// <summary>
/// One SECS-II data item: a list of items, or a typed array of values.
/// On the wire: a format byte (format code &lt;&lt; 2 | number of length bytes), 1-3 length bytes, then the data,
/// big-endian. A list's length is its item count; every other length is a byte count.
/// </summary>
    /// <summary>SECS-II item formats (SEMI E5). The value is the 6-bit format code that goes in the item header.</summary>
//hand written format bytes
public enum SecsFormat : byte
{
    List = 0b000000,
    Binary = 0b001000,
    Boolean = 0b001001,
    Ascii = 0b010000,
    //011 for ints
    //101 for unsigned ints
    //100 floats
    //shift 6 bit code by 2 
    I1 = 0b011001,
    I2 = 0b011010,
    I4 = 0b011100,
    I8 = 0b011000,
    F4 = 0b100100,
    F8 = 0b100000,
    U1 = 0b101001,
    U2 = 0b101010,
    U4 = 0b101100,
    U8 = 0b101000
}
public sealed class SecsItem
{
    public SecsFormat Format { get; }
    public IReadOnlyList<SecsItem> Items { get; }
    /// <summary>Raw big-endian data bytes (empty for a list).</summary>
    public byte[] Data { get; }

    SecsItem(SecsFormat format, IReadOnlyList<SecsItem> items, byte[] data)
    {
        Format = format;
        Items = items;
        Data = data;
    }

    public static SecsItem L(params SecsItem[] items) => new(SecsFormat.List, items, Array.Empty<byte>());
    public static SecsItem A(string text) => new(SecsFormat.Ascii, Array.Empty<SecsItem>(), Encoding.ASCII.GetBytes(text));
    public static SecsItem B(params byte[] bytes) => new(SecsFormat.Binary, Array.Empty<SecsItem>(), bytes);
    public static SecsItem Bool(bool value) => new(SecsFormat.Boolean, Array.Empty<SecsItem>(), new[] { (byte)(value ? 1 : 0) });
    public static SecsItem U1(byte value) => new(SecsFormat.U1, Array.Empty<SecsItem>(), new[] { value });

    public static SecsItem U2(ushort value)
    {
        var data = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(data, value);
        return new(SecsFormat.U2, Array.Empty<SecsItem>(), data);
    }

    public static SecsItem U4(uint value)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(data, value);
        return new(SecsFormat.U4, Array.Empty<SecsItem>(), data);
    }

    public static SecsItem I4(int value)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(data, value);
        return new(SecsFormat.I4, Array.Empty<SecsItem>(), data);
    }

    public static SecsItem F8(double value)
    {
        var data = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(data, value);
        return new(SecsFormat.F8, Array.Empty<SecsItem>(), data);
    }

    public string AsString() => Encoding.ASCII.GetString(Data);
    public uint AsUInt32() => Format switch
    {
        SecsFormat.U4 => BinaryPrimitives.ReadUInt32BigEndian(Data),
        SecsFormat.U2 => BinaryPrimitives.ReadUInt16BigEndian(Data),
        SecsFormat.U1 or SecsFormat.Binary or SecsFormat.Boolean => Data[0],
        _ => throw new InvalidOperationException($"{Format} is not an unsigned integer."),
    };
    public double AsDouble() => BinaryPrimitives.ReadDoubleBigEndian(Data);

    public byte[] Encode()
    {
        using var stream = new MemoryStream();
        HandWrittenEncode(stream);
        return stream.ToArray();
    }



public void HandWrittenEncode(MemoryStream stream)
{
    //memory stream growable byte buffer, encoder writes to it first the 
    //format byte
    //length byte
    //data 
    //  
    //then call ToArray to get the finished message in bytes
    int streamlength = Data.Length;
    //shift left 2 and then fill 2 empty bits with 1 length byte
    //byte formatByte= (byte)(((byte)Format <<2 )| 1);
    //byte lengthByte= (byte)Data.Length;
    //lists need special handling
    if(Format == SecsFormat.List)
    {
        streamlength=Items.Count;
    }
    byte[] databytes= Data;
    
    //work out how many length bytes we need for large inputs
    int lengthBytes =1;
        if(streamlength >255)
        {
            lengthBytes=2;
        }
        if(streamlength >65535)
        {
            lengthBytes=3;
        }

    byte formatByte= (byte)(((byte)Format <<2 )| lengthBytes);
    stream.WriteByte(formatByte);
    if (lengthBytes == 3) stream.WriteByte((byte)(streamlength >> 16));
    if (lengthBytes >= 2) stream.WriteByte((byte)(streamlength >> 8));
    stream.WriteByte((byte)streamlength);
    stream.Write(databytes);
    //write the itemns in order in stream
    foreach(var item in Items)
    {
        item.HandWrittenEncode(stream);    
    }
    //nice all tests passing!
    //

}
//ref lets the inner decode move the callers index s.t. the callers index 
public static SecsItem Decode(ReadOnlySpan<byte> bytes,  ref int index )
{
    //error handling for format byte
    if (index >= bytes.Length) throw new FormatException("No format byte.");
    byte formatByte= bytes[index];
    index +=1;
    
    //Shift right two keeps the top six bits to get the type 
    var formatCode= (SecsFormat)(formatByte >>2);
    
    //AND three  the bottom twoto get the length.
    var lengthBytes= formatByte & 3;
    //error handling forlength byte
    if (lengthBytes == 0 || index + lengthBytes > bytes.Length) throw new FormatException("Length bytes missing.");
    var length= 0;
    for (int i= 0; i < lengthBytes ; i++)
    {
        //and 8 to get bacl og length and or with the byte at the current index 
        length = (length<<8) | bytes[index];
        index +=1;
    }
   
//case for lists
if(formatCode == SecsFormat.List)
        {
            var items = new SecsItem[length];
            for (int i = 0; i < length; i++)
            {
             //call decode once per child recursicely   
              items[i] = Decode(bytes, ref index);  
            } 
            return new SecsItem(formatCode, items, Array.Empty<byte>());
        }



    //error handling for indexing
    if (index + length > bytes.Length) throw new FormatException("Data is cut short.");
    //build the SecsItem to return here
    var data = bytes.Slice(index, length).ToArray();
    index += length;


    return new SecsItem(formatCode, Array.Empty<SecsItem>(), data);

}
    // void EncodeTo(MemoryStream stream)
    // {
    //     int length = Format == SecsFormat.List ? Items.Count : Data.Length;
    //     int lengthBytes = length <= 0xFF ? 1 : length <= 0xFFFF ? 2 : 3;
    //     stream.WriteByte((byte)(((byte)Format << 2) | lengthBytes));
    //     for (int i = lengthBytes - 1; i >= 0; i--) stream.WriteByte((byte)(length >> (8 * i)));
    //     if (Format == SecsFormat.List)
    //         foreach (var item in Items) item.EncodeTo(stream);
    //     else
    //         stream.Write(Data);
    // }

    /// <summary>Decodes one item starting at <paramref name="offset"/> and moves the offset past it.</summary>
    // public static SecsItem Decode(ReadOnlySpan<byte> bytes, ref int offset)
    // {
    //     if (offset >= bytes.Length) throw new FormatException("Item header missing.");
    //     byte header = bytes[offset++];
    //     var format = (SecsFormat)(header >> 2);
    //     int lengthBytes = header & 0b11;
    //     if (lengthBytes == 0 || offset + lengthBytes > bytes.Length) throw new FormatException("Bad item length.");
    //     int length = 0;
    //     for (int i = 0; i < lengthBytes; i++) length = (length << 8) | bytes[offset++];

    //     if (format == SecsFormat.List)
    //     {
    //         var items = new SecsItem[length];
    //         for (int i = 0; i < length; i++) items[i] = Decode(bytes, ref offset);
    //         return new SecsItem(format, items, Array.Empty<byte>());
    //     }
    //     if (!Enum.IsDefined(format)) throw new FormatException($"Unsupported item format {(byte)format:X2}.");
    //     if (offset + length > bytes.Length) throw new FormatException("Item data runs past the message.");
    //     var data = bytes.Slice(offset, length).ToArray();
    //     offset += length;
    //     return new SecsItem(format, Array.Empty<SecsItem>(), data);
    // }

    public static SecsItem Decode(ReadOnlySpan<byte> bytes)
    {
        int offset = 0;
        return Decode(bytes, ref offset);
    }

    /// <summary>SML, the text form used in logs: &lt;L [2] &lt;A "x"&gt; &lt;U4 7&gt;&gt;.</summary>
    public string ToSml() => Format switch
    {
        SecsFormat.List => "<L [" + Items.Count + "]" + string.Concat(Items.Select(i => " " + i.ToSml())) + ">",
        SecsFormat.Ascii => "<A \"" + AsString() + "\">",
        SecsFormat.Binary => "<B 0x" + Convert.ToHexString(Data) + ">",
        SecsFormat.Boolean => "<BOOLEAN " + (Data[0] != 0 ? "T" : "F") + ">",
        SecsFormat.I4 => "<I4 " + BinaryPrimitives.ReadInt32BigEndian(Data) + ">",
        SecsFormat.F8 => "<F8 " + AsDouble().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ">",
        _ => "<" + Format + " " + AsUInt32() + ">",
    };
}

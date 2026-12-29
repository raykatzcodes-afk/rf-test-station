using System.Text;

namespace Contracts;

/// <summary>
/// The framed ASCII packet the test software and the device firmware exchange over the serial link:
/// <code>$ CC LL payload * XXXX</code>
/// CC = command (2 hex digits), LL = payload length (2 hex digits), XXXX = CRC-16/CCITT-FALSE of
/// "CC LL payload" (4 hex digits). Lines end with CR LF.
/// </summary>
public static class Packet
{
    public const char Start = '$';
    public const char ChecksumMark = '*';
    public const int MaxPayload = 255;

    public static string Create(string command, string payload)
    {
        if (command.Length != 2) throw new ArgumentException("Command must be 2 hex digits.", nameof(command));
        if (payload.Length > MaxPayload) throw new ArgumentException("Payload too long.", nameof(payload));
        string body = command + payload.Length.ToString("X2") + payload;
        return Start + body + ChecksumMark + Crc16(body);
    }

    /// <summary>Splits a packet into (command, payload). False when the frame, length or CRC is wrong.</summary>
    public static bool TryDecode(string packet, out string command, out string payload)
    {
        command = payload = "";
        // shortest packet: $ CC LL * XXXX
        if (packet.Length < 10 || packet[0] != Start) return false;
        int mark = packet.Length - 5;
        if (packet[mark] != ChecksumMark) return false;
        string body = packet.Substring(1, mark - 1);
        if (!int.TryParse(body.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out int length)) return false;
        if (body.Length != 4 + length) return false;
        if (!string.Equals(Crc16(body), packet[(mark + 1)..], StringComparison.OrdinalIgnoreCase)) return false;
        command = body[..2];
        payload = body[4..];
        return true;
    }

    /// <summary>CRC-16/CCITT-FALSE (poly 0x1021, start 0xFFFF) as 4 upper-case hex digits.</summary>
    // public static string Crc16(string text)
    // {
    //     ushort crc = 0xFFFF;
    //     foreach (byte b in Encoding.ASCII.GetBytes(text))
    //     {
    //         crc ^= (ushort)(b << 8);
    //         for (int i = 0; i < 8; i++)
    //             crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
    //     }
    //     return crc.ToString("X4");
    // }
    //Handwritten for learning
    //crc is a 16 bit fingerprint that bad packets... sender adds it to the end
    //The receiver works it out again, and check for match

    public static string Crc16(string receivedText)
    {
        ushort crc= 0xFFFF;
        foreach(byte b in Encoding.ASCII.GetBytes(receivedText))
        {
            // the shift to get it back to 16 bits, goes to 32 and Ushort quietly turns it into a 32 bit int
            ushort shifted = (ushort)(b << 8);
            //cast and xor with the shifted 
            crc = (ushort)(crc ^ shifted);
            //inner loop run 8 times to 
            for(int i=0; i<8;i++)
            {


                //check top bit before shift, if 1 XOR with crc 1021 otherwise only shift
                //0x8000 in binary i 1 +fifteen 0's so all spots get wiped to 0
                bool topBit = (crc & 0x8000) != 0;
                //this needs to be after check or you lose the bit before calculations
                crc= (ushort)(crc<<1);
                if(topBit)
                {
                    crc= (ushort)(crc ^ 0x1021);
                }
            }
        }


            return crc.ToString("X4");
    } 
}

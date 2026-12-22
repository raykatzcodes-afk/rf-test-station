namespace Contracts;

/// <summary>
/// One-byte operation codes of the unit's serial test port, as two hex digits. The unit answers a request
/// with the same code plus 0x80, so 02 (read serial) is answered by 82. The simulated firmware uses these too.
/// </summary>
public static class Opcode
{
    public const string ReadFirmware = "01";
    /// <summary>Answered with an empty payload when the unit has no serial number yet.</summary>
    public const string ReadSerial = "02";
    public const string WriteSerial = "03";
    /// <summary>Makes the unit create and store a new secret key, and return it this one time.</summary>
    public const string CreateKey = "04";
    public const string ReadKeyHash = "05";
    public const string ReadTemperature = "06";
    /// <summary>After this, the serial number and key can no longer change.</summary>
    public const string LockConfig = "07";
    /// <summary>Sent by the unit when it refuses a request; the payload says why.</summary>
    public const string Refused = "FF";

    public static string ReplyTo(string request) => (Convert.ToInt32(request, 16) | 0x80).ToString("X2");
}

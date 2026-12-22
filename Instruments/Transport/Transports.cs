using System.Globalization;

namespace Instruments.Transport;

public static class Transports
{
    /// <summary>"host:port" is a network instrument, anything else is a COM port name. Nothing is opened yet.</summary>
    /// <exception cref="ArgumentException">The part after the colon is not a port number.</exception>
    public static ISerialTransport ForAddress(string address)
    {
        int colon = address.LastIndexOf(':');
        if (colon < 0) return new SerialPortTransport(address);
        if (colon == 0 || !int.TryParse(address.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
            throw new ArgumentException($"'{address}' is not a host:port address.");
        return new TcpTransport(address[..colon], port);
    }
}

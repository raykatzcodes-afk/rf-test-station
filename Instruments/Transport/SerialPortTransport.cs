using System.IO.Ports;

namespace Instruments.Transport;

/// <summary>A real COM port (USB CDC instruments show up as one).</summary>
public sealed class SerialPortTransport : ISerialTransport
{
    readonly SerialPort port;

    public SerialPortTransport(string portName, int baudRate = 115200)
    {
        // DTR on: USB CDC devices only send once the host raises it.
        port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One) {
            DtrEnable = true,
            WriteTimeout = 1000,
            // Streaming instruments send hundreds of kB a second; the default 4 kB buffer stalls them.
            ReadBufferSize = 1 << 20,
        };
    }

    public string Name => port.PortName;
    public bool IsOpen => port.IsOpen;

    /// <summary>COM ports present on this computer, in name order.</summary>
    public static string[] GetPortNames()
    {
        try
        {
            return SerialPort.GetPortNames().Distinct().OrderBy(n => n.Length).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    public void Open()
    {
        if (port.IsOpen) return;
        try
        {
            port.Open();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            throw new InstrumentException($"Could not open {port.PortName}: {ex.Message}", ex);
        }
    }

    public void Close()
    {
        try
        {
            if (port.IsOpen) port.Close();
        }
        catch (IOException)
        {
            // The device was unplugged; there is nothing left to close.
        }
    }

    public void Write(byte[] data)
    {
        try
        {
            port.Write(data, 0, data.Length);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException)
        {
            throw new InstrumentException($"Write to {port.PortName} failed: {ex.Message}", ex);
        }
    }

    public int Read(byte[] buffer, int timeoutMs)
    {
        try
        {
            port.ReadTimeout = Math.Max(1, timeoutMs);
            return port.Read(buffer, 0, buffer.Length);
        }
        catch (TimeoutException)
        {
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            throw new InstrumentException($"Read from {port.PortName} failed: {ex.Message}", ex);
        }
    }

    public void Dispose()
    {
        Close();
        try
        {
            port.Dispose();
        }
        catch (IOException)
        {
            // Some USB serial devices report an error as the handle closes; the port is released all the same.
        }
    }
}

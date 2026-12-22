using System.Net;
using System.Net.Sockets;

namespace Instruments.Transport;

/// <summary>A byte pipe over TCP, for instruments on the network. Used for the emulated Pico W.</summary>
public sealed class TcpTransport : ISerialTransport
{
    const int ConnectTimeoutMs = 2000;
    readonly string host;
    readonly int port;
    Socket? socket;

    public TcpTransport(string host, int port)
    {
        this.host = host;
        this.port = port;
    }

    public string Name => host + ":" + port;
    public bool IsOpen => socket is not null;

    public void Open()
    {
        if (IsOpen) return;
        var candidate = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, SendTimeout = 1000 };
        try
        {
            using var timeout = new CancellationTokenSource(ConnectTimeoutMs);
            // IPv4 first: on Windows "localhost" starts with IPv6, and a refused try there takes about
            // two seconds, which would use up the timeout before IPv4 gets its turn.
            var addresses = Dns.GetHostAddresses(host).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
            candidate.ConnectAsync(addresses, port, timeout.Token).AsTask().GetAwaiter().GetResult();
            socket = candidate;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            candidate.Dispose();
            throw new InstrumentException($"Could not connect to {Name}: {(ex is SocketException ? ex.Message : "timed out")}", ex);
        }
    }

    public void Close()
    {
        socket?.Dispose();
        socket = null;
    }

    public void Write(byte[] data)
    {
        try
        {
            Connected().Send(data);
        }
        catch (SocketException ex)
        {
            Close();
            throw new InstrumentException($"Write to {Name} failed: {ex.Message}", ex);
        }
    }

    public int Read(byte[] buffer, int timeoutMs)
    {
        try
        {
            var connected = Connected();
            if (!connected.Poll(TimeSpan.FromMilliseconds(Math.Max(1, timeoutMs)), SelectMode.SelectRead)) return 0;
            int read = connected.Receive(buffer);
            if (read > 0) return read;
        }
        catch (SocketException ex)
        {
            Close();
            throw new InstrumentException($"Read from {Name} failed: {ex.Message}", ex);
        }
        // Readable with nothing to read means the other end closed the connection.
        Close();
        throw new InstrumentException($"{Name} closed the connection.");
    }

    Socket Connected() => socket ?? throw new InstrumentException($"{Name} is not open.");

    public void Dispose() => Close();
}

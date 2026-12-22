using System.Net;
using System.Net.Sockets;

namespace SecsGem;

/// <summary>A collection event (S6F11) or alarm (S5F1) the host received from a piece of equipment.</summary>
public record GemReport(DateTime AtUtc, string Equipment, string Message, string Sml);

/// <summary>
/// The factory host's end of the link (the MES side). Passive: it listens, and equipment connects.
/// Handles the session (Select, Linktest, Separate) and the GEM messages this station sends:
/// S1F13 establish communications, S6F11 event report, S5F1 alarm report.
/// </summary>
public sealed class GemHost : IDisposable
{
    readonly TcpListener listener;
    readonly CancellationTokenSource stop = new();
    readonly List<GemReport> log = new();

    public GemHost(int port)
    {
        listener = new TcpListener(IPAddress.Loopback, port);
    }

    /// <summary>The port actually bound (useful when 0 was asked for).</summary>
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public event Action<GemReport>? ReportReceived;

    public IReadOnlyList<GemReport> Log
    {
        get { lock (log) return log.ToArray(); }
    }

    public void Start()
    {
        listener.Start();
        _ = AcceptLoop();
    }

    async Task AcceptLoop()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                _ = Serve(client);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    async Task Serve(TcpClient client)
    {
        string equipment = "?";
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                while (await HsmsMessage.ReadAsync(stream, stop.Token) is { } message)
                {
                    HsmsMessage? reply = null;
                    switch (message.Type)
                    {
                        case HsmsType.SelectRequest:
                            reply = HsmsMessage.Control(HsmsType.SelectResponse, message.SystemBytes);
                            break;
                        case HsmsType.LinktestRequest:
                            reply = HsmsMessage.Control(HsmsType.LinktestResponse, message.SystemBytes);
                            break;
                        case HsmsType.SeparateRequest:
                            return;
                        case HsmsType.Data:
                            if (message is { Stream: 1, Function: 13 })
                            {
                                // S1F13 body: L,2 <A MDLN> <A SOFTREV>. Reply S1F14: COMMACK 0 = accepted.
                                if (message.Body is { Items.Count: > 0 }) equipment = message.Body.Items[0].AsString();
                                reply = message.Reply(SecsItem.L(SecsItem.B(0), SecsItem.L()));
                            }
                            else if (message is { Stream: 6, Function: 11 })
                            {
                                reply = message.Reply(SecsItem.B(0)); // S6F12: ACKC6 0 = accepted
                            }
                            else if (message is { Stream: 5, Function: 1 })
                            {
                                reply = message.Reply(SecsItem.B(0)); // S5F2: ACKC5 0 = accepted
                            }
                            else if (message.ReplyExpected)
                            {
                                // S9F5: unrecognised function. Its body is the offending header.
                                reply = new HsmsMessage(message.SessionId, 9, 5, false, HsmsType.Data, message.SystemBytes,
                                    SecsItem.B(message.ToBytes().AsSpan(4, HsmsMessage.HeaderLength).ToArray()));
                            }
                            Record(equipment, message);
                            break;
                    }
                    if (reply is not null) await stream.WriteAsync(reply.ToBytes(), stop.Token);
                }
            }
            catch (Exception e) when (e is IOException or FormatException or OperationCanceledException or SocketException)
            {
                // A broken or badly behaved connection only ends that connection.
            }
        }
    }

    void Record(string equipment, HsmsMessage message)
    {
        var report = new GemReport(DateTime.UtcNow, equipment, message.Name, message.Body?.ToSml() ?? "");
        lock (log)
        {
            log.Add(report);
            if (log.Count > 200) log.RemoveAt(0);
        }
        ReportReceived?.Invoke(report);
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }
}

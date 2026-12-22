using System.Net.Sockets;

namespace SecsGem;

/// <summary>
/// The equipment's end of the link: this test station. Active: it connects to the host, selects the
/// session, establishes communications (S1F13), then reports events (S6F11) and alarms (S5F1).
/// One request at a time; each waits for its reply (T3 timeout).
/// </summary>
public sealed class GemEquipment : IDisposable
{
    /// <summary>Collection event ids this station reports.</summary>
    public const uint TestCompletedEvent = 1001;
    public const uint TestStartedEvent = 1000;
    /// <summary>Alarm id: the slot's instruments failed their self-test.</summary>
    public const uint SelfTestAlarm = 2001;

    readonly string host;
    readonly int port;
    readonly string modelName;
    readonly string softwareRevision;
    readonly ushort sessionId;
    readonly TimeSpan replyTimeout;
    readonly SemaphoreSlim gate = new(1, 1);
    TcpClient? client;
    uint systemBytes;
    uint dataId;

    public GemEquipment(string host, int port, string modelName, string softwareRevision, ushort sessionId = 1, int replyTimeoutMilliseconds = 3000)
    {
        this.host = host;
        this.port = port;
        this.modelName = modelName;
        this.softwareRevision = softwareRevision;
        this.sessionId = sessionId;
        replyTimeout = TimeSpan.FromMilliseconds(replyTimeoutMilliseconds);
    }

    public bool Connected => client?.Connected == true;

    /// <summary>S6F11 for a finished test: one report holding the values the MES tracks per unit.</summary>
    public Task<bool> ReportTestCompleted(int slot, string serialNumber, string stage, bool passed, string failureCode, int cycleTimeMs) =>
        SendEvent(TestCompletedEvent, SecsItem.U1((byte)slot), SecsItem.A(serialNumber), SecsItem.A(stage),
            SecsItem.Bool(passed), SecsItem.A(failureCode), SecsItem.U4((uint)cycleTimeMs));

    public Task<bool> ReportTestStarted(int slot, string stage) =>
        SendEvent(TestStartedEvent, SecsItem.U1((byte)slot), SecsItem.A(stage));

    /// <summary>S6F11: L,3 DATAID, CEID, L,1 of L,2 RPTID, L,n values. Report id = event id here.</summary>
    public async Task<bool> SendEvent(uint eventId, params SecsItem[] values)
    {
        var body = SecsItem.L(SecsItem.U4(Interlocked.Increment(ref dataId)), SecsItem.U4(eventId),
            SecsItem.L(SecsItem.L(SecsItem.U4(eventId), SecsItem.L(values))));
        var reply = await Request(6, 11, body);
        return reply?.Body is { Format: SecsFormat.Binary } ack && ack.Data[0] == 0;
    }

    /// <summary>S5F1: L,3 ALCD (bit 8 set = alarm on), ALID, ALTX.</summary>
    public async Task<bool> SendAlarm(uint alarmId, bool set, string text)
    {
        var body = SecsItem.L(SecsItem.B((byte)(set ? 0x80 : 0x00)), SecsItem.U4(alarmId), SecsItem.A(text));
        var reply = await Request(5, 1, body);
        return reply?.Body is { Format: SecsFormat.Binary } ack && ack.Data[0] == 0;
    }

    /// <summary>Sends a primary message and returns its reply, or null if the host can't be reached or doesn't answer in time.</summary>
    public async Task<HsmsMessage?> Request(byte stream, byte function, SecsItem? body)
    {
        await gate.WaitAsync();
        try
        {
            if (!Connected && !await Connect()) return null;
            return await Exchange(new HsmsMessage(sessionId, stream, function, true, HsmsType.Data, ++systemBytes, body));
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or FormatException)
        {
            Drop();
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    async Task<bool> Connect()
    {
        Drop();
        client = new TcpClient();
        using (var timeout = new CancellationTokenSource(replyTimeout))
            await client.ConnectAsync(host, port, timeout.Token);

        var selected = await Exchange(HsmsMessage.Control(HsmsType.SelectRequest, ++systemBytes));
        if (selected?.Type != HsmsType.SelectResponse) return false;

        var established = await Exchange(new HsmsMessage(sessionId, 1, 13, true, HsmsType.Data, ++systemBytes,
            SecsItem.L(SecsItem.A(modelName), SecsItem.A(softwareRevision))));
        // S1F14: L,2 COMMACK, L,0. COMMACK 0 = accepted.
        return established?.Body is { Items.Count: > 0 } answer && answer.Items[0].Data[0] == 0;
    }

    async Task<HsmsMessage?> Exchange(HsmsMessage message)
    {
        var stream = client!.GetStream();
        using var timeout = new CancellationTokenSource(replyTimeout);
        await stream.WriteAsync(message.ToBytes(), timeout.Token);
        while (await HsmsMessage.ReadAsync(stream, timeout.Token) is { } reply)
        {
            if (reply.SystemBytes == message.SystemBytes) return reply;
        }
        return null;
    }

    void Drop()
    {
        client?.Dispose();
        client = null;
    }

    public void Dispose() => Drop();
}

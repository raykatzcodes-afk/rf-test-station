using Contracts;
using Instruments.Interfaces;

namespace GenericTester.Testing;

/// <summary>Question and answer with the unit over its serial test port.</summary>
public sealed class UnitPort(ISlotInstruments instruments, RunTimings timings)
{
    /// <summary>
    /// Sends a request and waits for its answer, trying again after silence, a damaged packet, a refusal
    /// or an answer that <paramref name="accept"/> turns down.
    /// </summary>
    /// <returns>The answer's payload, or null when no try got an acceptable one.</returns>
    public async Task<string?> Ask(string opcode, string payload = "", int tries = 3, Predicate<string>? accept = null, CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; attempt <= tries; attempt++)
        {
            if (attempt > 1) await Task.Delay(timings.BetweenTries, cancellationToken);
            string? answer = await AskOnce(opcode, payload, cancellationToken);
            if (answer is not null && (accept is null || accept(answer))) return answer;
        }
        return null;
    }

    async Task<string?> AskOnce(string opcode, string payload, CancellationToken cancellationToken)
    {
        var port = instruments.DevicePort;
        // Completed on the port's receive thread; the flag makes this method carry on elsewhere, not on that thread.
        var answered = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Receive(string raw)
        {
            string line = raw.Trim();
            if (line == "") return;
            bool isPacket = Packet.TryDecode(line, out string replyCode, out string value);
            // A new key is sent back in the clear this one time. Keep it off the screen.
            bool isKey = opcode == Opcode.CreateKey && line[0] == Packet.Start;
            instruments.LogTraffic("<- " + (isKey ? "(key, not shown)" : line));

            if (isPacket && replyCode == Opcode.ReplyTo(opcode)) answered.TrySetResult(value);
            else if (line[0] == Packet.Start) answered.TrySetResult(null);   // refused or damaged: no point waiting longer
            // Anything else is boot or debug text; keep listening.
        }

        port.DataReceived += Receive;
        try
        {
            port.Open();
            string request = Packet.Create(opcode, payload);
            instruments.LogTraffic("-> " + request);
            port.WriteLine(request);
            return await answered.Task.WaitAsync(TimeSpan.FromMilliseconds(timings.Reply), cancellationToken);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            port.DataReceived -= Receive;
            port.Close();
        }
    }
}

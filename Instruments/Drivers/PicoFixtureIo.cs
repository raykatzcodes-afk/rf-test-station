using System.Globalization;
using System.Text;
using Instruments.Interfaces;
using Instruments.Simulated;
using Instruments.Transport;

namespace Instruments.Drivers;

/// <summary>
/// A Raspberry Pi Pico W as the slot's fixture I/O: 8 switch lines and 3 analog inputs.
/// It runs the firmware in the repo's pico folder: one text command per line, one reply line each
/// ("OK ..." or "ERR ..."). A real board is on a COM port; the emulated one is at a host:port.
/// </summary>
public sealed class PicoFixtureIo : IFixtureIo, IDisposable
{
    const int ReplyTimeoutMs = 1000;
    readonly ISerialTransport transport;
    readonly object gate = new();
    readonly StringBuilder received = new();
    bool? emulated;

    public PicoFixtureIo(ISerialTransport transport)
    {
        this.transport = transport;
    }

    public int SwitchCount => 8;
    public int AdcChannelCount => 3;

    public string Identify()
    {
        string identity = Command("ID?");
        if (!identity.StartsWith("GenericTester fixture,", StringComparison.Ordinal))
            throw new InstrumentException($"The device on {transport.Name} is not a fixture controller. It answered '{identity}'.");
        emulated = identity.EndsWith(",emulated", StringComparison.Ordinal);
        return identity;
    }

    public bool Ping()
    {
        try
        {
            Identify();
            return true;
        }
        catch (InstrumentException)
        {
            return false;
        }
    }

    public void SetSwitch(int relay, bool closed)
    {
        Check(relay, SwitchCount, nameof(relay));
        Command($"SW {relay} {(closed ? 1 : 0)}");
    }

    public bool ReadSwitch(int relay)
    {
        Check(relay, SwitchCount, nameof(relay));
        return Command($"SW? {relay}") == "1";
    }

    public double ReadVolts(int channel)
    {
        Check(channel, AdcChannelCount, nameof(channel));
        string answer = Command($"ADC? {channel}");
        if (!int.TryParse(answer, NumberStyles.None, CultureInfo.InvariantCulture, out int millivolts))
            throw new InstrumentException($"The Pico on {transport.Name} answered '{answer}' to a voltage read.");
        return millivolts / 1000.0;
    }

    /// <summary>True for the emulated board, which can be told what its inputs are wired to.</summary>
    public bool IsEmulated
    {
        get
        {
            if (emulated is null) Identify();
            return emulated == true;
        }
    }

    /// <summary>Emulated board only: the voltage input 0 sees while a switch is on.</summary>
    public void SetEmulatedRail(int relay, double volts)
    {
        Check(relay, SwitchCount, nameof(relay));
        Command($"EMU RAIL {relay} {(int)Math.Round(volts * 1000)}");
    }

    static void Check(int index, int count, string name)
    {
        if (index < 0 || index >= count) throw new ArgumentOutOfRangeException(name, $"Must be 0 to {count - 1}.");
    }

    /// <summary>Sends one command and returns what follows "OK".</summary>
    string Command(string command)
    {
        lock (gate)
        {
            string reply;
            if (transport.IsOpen)
            {
                try
                {
                    reply = Exchange(command);
                }
                catch (InstrumentException)
                {
                    // The link was up earlier and has gone (board replugged, container restarted): reconnect once.
                    // Safe to send again, because every command sets or reads a state.
                    transport.Close();
                    reply = Exchange(command);
                }
            }
            else
            {
                reply = Exchange(command);
            }
            if (reply.StartsWith("ERR", StringComparison.Ordinal))
                throw new InstrumentException($"The Pico on {transport.Name} refused '{command}': {reply[3..].Trim()}");
            return reply[2..].Trim();
        }
    }

    string Exchange(string command)
    {
        if (!transport.IsOpen)
        {
            transport.Open();
            received.Clear();
        }
        transport.Write(Encoding.ASCII.GetBytes(command + "\n"));

        var buffer = new byte[256];
        var giveUpAt = DateTime.UtcNow.AddMilliseconds(ReplyTimeoutMs);
        do
        {
            received.Append(Encoding.ASCII.GetString(buffer, 0, transport.Read(buffer, 50)));
            while (TakeLine() is { } line)
            {
                // Anything else is boot text from the board, not a reply.
                if (line == "OK" || line.StartsWith("OK ", StringComparison.Ordinal) || line.StartsWith("ERR", StringComparison.Ordinal)) return line;
            }
        }
        while (DateTime.UtcNow < giveUpAt);

        transport.Close(); // a late reply must not be taken as the answer to the next command
        throw new InstrumentException($"No Pico fixture controller answered on {transport.Name}. Check the address, and that the firmware is running.");
    }

    string? TakeLine()
    {
        string text = received.ToString();
        int end = text.IndexOf('\n');
        if (end < 0) return null;
        received.Remove(0, end + 1);
        return text[..end].Trim();
    }

    public void Dispose() => transport.Dispose();
}

/// <summary>
/// Joins the simulated device to the emulated Pico: before each reading the Pico is told what the
/// device's rails are at, so a device with a low rail fails through the Pico as it would on a bench.
/// A real Pico measures whatever is really wired to it.
/// </summary>
public sealed class NestLinkedPico : IFixtureIo, IDisposable
{
    readonly PicoFixtureIo pico;
    readonly SimulatedNest nest;

    public NestLinkedPico(PicoFixtureIo pico, SimulatedNest nest)
    {
        this.pico = pico;
        this.nest = nest;
    }

    public bool IsEmulated => pico.IsEmulated;
    public int SwitchCount => pico.SwitchCount;
    public int AdcChannelCount => pico.AdcChannelCount;
    public string Identify() => pico.Identify();
    public bool Ping() => pico.Ping();
    public void SetSwitch(int relay, bool closed) => pico.SetSwitch(relay, closed);
    public bool ReadSwitch(int relay) => pico.ReadSwitch(relay);

    public double ReadVolts(int channel)
    {
        if (pico.IsEmulated)
        {
            var device = nest.Device is { Powered: true } powered ? powered : null;
            pico.SetEmulatedRail(SimulatedFixtureIo.Rail1V8Switch, device?.Rail1V8 ?? 0);
            pico.SetEmulatedRail(SimulatedFixtureIo.Rail3V3Switch, device?.Rail3V3 ?? 0);
        }
        return pico.ReadVolts(channel);
    }

    public void Dispose() => pico.Dispose();
}

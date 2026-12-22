using System.Globalization;
using Contracts;
using Instruments.Simulated;

namespace GenericTester.Testing;

/// <summary>
/// What each stage checks, in order. A plan is only a list, so adding, dropping or reordering a check is a
/// one-line change here, and any step can be run on its own in a test.
/// </summary>
public static class TestPlans
{
    public const double SupplyVolts = 3.3;
    /// <summary>A rail may be this fraction away from its nominal voltage.</summary>
    const double RailTolerance = 0.10;
    const int SweepPoints = 401;

    public static IReadOnlyList<TestStep> For(Stage stage) => stage == Stage.PCBA ? Board : EndOfLine;

    static readonly IReadOnlyList<TestStep> Board =
    [
        new("Instruments answer", InstrumentsAnswer),
        new("Power up", PowerUp),
        Rail("1.8 V rail", SimulatedFixtureIo.Rail1V8Switch, 1.8, FailureCodes.Rail1V8),
        Rail("3.3 V rail", SimulatedFixtureIo.Rail3V3Switch, 3.3, FailureCodes.Rail3V3),
        new("Install released firmware", InstallFirmware),
        new("Give serial number", GiveSerialNumber),
        new("Create secret key", CreateKey),
        new("Temperature sensor", Temperature),
    ];

    static readonly IReadOnlyList<TestStep> EndOfLine =
    [
        new("Instruments answer", InstrumentsAnswer),
        new("Power up", PowerUp),
        new("Passed board test", HasSerialNumber),
        new("Released firmware", FirmwareIsReleased),
        new("Sweep RF filter", SweepFilter),
        new("Filter loss", (run, _) => FilterCheck(run, FailureCodes.InsertionLoss,
            f => f.LossDb <= run.Product.MaxLossDb, f => $"{f.LossDb:0.00} dB, at most {run.Product.MaxLossDb:0.00}")),
        new("Filter centre", (run, _) => FilterCheck(run, FailureCodes.CenterFrequency,
            f => Math.Abs(f.CenterMHz - run.Product.CenterMHz) <= run.Product.CenterToleranceMHz,
            f => $"{f.CenterMHz:0.0} MHz, within {run.Product.CenterToleranceMHz:0} of {run.Product.CenterMHz:0}")),
        new("Filter bandwidth", (run, _) => FilterCheck(run, FailureCodes.Bandwidth,
            f => f.WidthMHz >= run.Product.MinBandwidthMHz, f => $"{f.WidthMHz:0.0} MHz, at least {run.Product.MinBandwidthMHz:0}")),
        new("Lock configuration", LockConfiguration),
    ];

    // --- Power and rails ---

    static async Task<StepResult> InstrumentsAnswer(RunContext run, CancellationToken cancel)
    {
        bool allAnswered = await Blocking.Run(run.Instruments.CheckInstruments);
        string report = run.Instruments.InstrumentReport;
        return allAnswered ? StepResult.Ok(report) : StepResult.Bad(FailureCodes.SelfTest, report);
    }

    static async Task<StepResult> PowerUp(RunContext run, CancellationToken cancel)
    {
        var supply = run.Instruments.PowerSupply;
        await Blocking.Run(() => supply.SetOutput(false));   // start from cold, whatever was left on
        await Task.Delay(run.Timings.Settle, cancel);
        await Blocking.Run(() =>
        {
            supply.SetVoltage(SupplyVolts);
            supply.SetOutput(true);
        });
        await Task.Delay(run.Limits.BootWaitMs, cancel);

        double current = await Blocking.Run(supply.MeasureCurrentMa);
        run.Readings.CurrentMa = current;
        return StepResult.Judge(current >= run.Limits.MinCurrentMa && current <= run.Limits.MaxCurrentMa,
            run.Instruments.SupplyMeasuresDevice, FailureCodes.Current,
            Text($"{current:0.0} mA, allowed {run.Limits.MinCurrentMa:0} to {run.Limits.MaxCurrentMa:0}"));
    }

    static TestStep Rail(string name, int fixtureSwitch, double nominal, string failureCode) => new(name, async (run, cancel) =>
    {
        var fixture = run.Instruments.FixtureIo;
        await Blocking.Run(() => fixture.SetSwitch(fixtureSwitch, true));
        await Task.Delay(run.Timings.Settle, cancel);
        double volts = await Blocking.Run(() =>
        {
            double reading = fixture.ReadVolts(0);
            fixture.SetSwitch(fixtureSwitch, false);
            return reading;
        });

        double margin = nominal * RailTolerance;
        return StepResult.Judge(Math.Abs(volts - nominal) < margin, run.Instruments.FixtureMeasuresDevice, failureCode,
            Text($"{volts:0.000} V, allowed {nominal - margin:0.00} to {nominal + margin:0.00}"));
    });

    // --- Firmware and identity ---

    static async Task<StepResult> InstallFirmware(RunContext run, CancellationToken cancel)
    {
        string wanted = run.Limits.ReleasedFirmware;
        string? found = await ReadFirmware(run, cancel);
        if (found is null) return NoAnswer("firmware version");
        if (found == wanted) return StepResult.Skip($"Already has {wanted}");

        // Not cancellable: stopping halfway through a flash could leave the unit without working firmware.
        int timeout = run.Limits.FlashTimeoutMs;
        bool flashed;
        try
        {
            flashed = await Blocking.Run(() => run.Instruments.Programmer.Program(1, timeout)).WaitAsync(TimeSpan.FromMilliseconds(timeout), CancellationToken.None);
        }
        catch (TimeoutException)
        {
            return StepResult.Bad(FailureCodes.Programming, $"Programmer not finished after {timeout} ms");
        }
        if (!flashed) return StepResult.Bad(FailureCodes.Programming, $"Programmer could not write {wanted} over {found}");

        await Task.Delay(run.Limits.BootWaitMs, cancel);
        string? now = await ReadFirmware(run, cancel);
        return now == wanted
            ? StepResult.Ok($"Updated {found} to {now}")
            : StepResult.Bad(FailureCodes.FirmwareRecheck, $"Wrote {wanted}, but the unit reports {now ?? "nothing"}");
    }

    static async Task<StepResult> FirmwareIsReleased(RunContext run, CancellationToken cancel)
    {
        string? found = await ReadFirmware(run, cancel);
        if (found is null) return NoAnswer("firmware version");
        return found == run.Limits.ReleasedFirmware
            ? StepResult.Ok(found)
            : StepResult.Bad(FailureCodes.FirmwareMismatch, $"Has {found}, released is {run.Limits.ReleasedFirmware}");
    }

    static async Task<string?> ReadFirmware(RunContext run, CancellationToken cancel)
    {
        string? version = await run.Unit.Ask(Opcode.ReadFirmware, accept: v => v != "", cancellationToken: cancel);
        if (version is not null) run.Readings.Firmware = version;
        return version;
    }

    static async Task<StepResult> GiveSerialNumber(RunContext run, CancellationToken cancel)
    {
        string? existing = await run.Unit.Ask(Opcode.ReadSerial, cancellationToken: cancel);
        if (existing is null) return NoAnswer("serial number");
        if (existing != "")
        {
            // A board back from repair keeps the number its history is filed under.
            run.Readings.SerialNumber = existing;
            return StepResult.Skip($"Keeps {existing}");
        }

        string? serial = await run.Mes.ReserveSerialAsync(run.Product.Code, cancel);
        if (serial is null) return StepResult.Bad(FailureCodes.SerialWrite, "The MES gave no serial number");
        if (await run.Unit.Ask(Opcode.WriteSerial, serial, cancellationToken: cancel) is null)
            return StepResult.Bad(FailureCodes.SerialWrite, $"The unit did not take {serial}");
        if (await run.Unit.Ask(Opcode.ReadSerial, accept: s => s == serial, cancellationToken: cancel) is null)
            return StepResult.Bad(FailureCodes.SerialVerify, $"{serial} did not read back");

        run.Readings.SerialNumber = serial;
        return StepResult.Ok(serial);
    }

    static async Task<StepResult> HasSerialNumber(RunContext run, CancellationToken cancel)
    {
        string? serial = await run.Unit.Ask(Opcode.ReadSerial, cancellationToken: cancel);
        if (serial is null) return NoAnswer("serial number");
        if (serial == "") return StepResult.Bad(FailureCodes.NotBoardTested, "No serial number: this unit skipped board test");
        run.Readings.SerialNumber = serial;
        return StepResult.Ok(serial);
    }

    static async Task<StepResult> CreateKey(RunContext run, CancellationToken cancel)
    {
        const int keyBytes = 16;
        // One try: asking twice would make a second key.
        string? key = await run.Unit.Ask(Opcode.CreateKey, tries: 1, accept: k => k.Length == 2 * keyBytes && k.All(char.IsAsciiHexDigit), cancellationToken: cancel);
        if (key is null) return StepResult.Bad(FailureCodes.AuthKeyCreate, "The unit returned no usable key");

        // Comparing hashes proves the unit stored the same key it sent, without reading the key out again.
        string expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Convert.FromHexString(key)));
        string? stored = await run.Unit.Ask(Opcode.ReadKeyHash, cancellationToken: cancel);
        if (stored is null) return NoAnswer("key hash");
        return stored.Equals(expected, StringComparison.OrdinalIgnoreCase)
            ? StepResult.Ok($"Stored; SHA-256 starts {expected[..8]}")
            : StepResult.Bad(FailureCodes.AuthKeyHash, "The unit stored a different key from the one it sent");
    }

    static async Task<StepResult> LockConfiguration(RunContext run, CancellationToken cancel) =>
        await run.Unit.Ask(Opcode.LockConfig, cancellationToken: cancel) is null
            ? StepResult.Bad(FailureCodes.ConfigLock, "The unit did not confirm the lock")
            : StepResult.Ok("Serial number and key are now fixed");

    // --- Sensor and filter ---

    static async Task<StepResult> Temperature(RunContext run, CancellationToken cancel)
    {
        double celsius = 0;
        string? answer = await run.Unit.Ask(Opcode.ReadTemperature,
            accept: t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out celsius), cancellationToken: cancel);
        if (answer is null) return NoAnswer("temperature");
        run.Readings.TemperatureC = celsius;
        return StepResult.Judge(celsius >= run.Limits.MinTemperatureC && celsius <= run.Limits.MaxTemperatureC, true, FailureCodes.Temperature,
            Text($"{celsius:0.0} C, allowed {run.Limits.MinTemperatureC:0} to {run.Limits.MaxTemperatureC:0}"));
    }

    static async Task<StepResult> SweepFilter(RunContext run, CancellationToken cancel)
    {
        // Twice the minimum bandwidth each side of centre, so even a badly detuned filter shows both edges
        double halfSpan = 2 * run.Product.MinBandwidthMHz;
        double startHz = (run.Product.CenterMHz - halfSpan) * 1e6, stopHz = (run.Product.CenterMHz + halfSpan) * 1e6;
        run.Instruments.LogTraffic(Text($"VNA S21 {startHz / 1e6:0}-{stopHz / 1e6:0} MHz, {SweepPoints} points"));

        var trace = await Blocking.Run(() => run.Instruments.NetworkAnalyzer.SweepS21(startHz, stopHz, SweepPoints));
        run.Readings.Filter = Passband.Find(trace, startHz, stopHz);
        return run.Readings.Filter is null
            ? StepResult.Bad(FailureCodes.SweepFailed, "No passband in the sweep")
            : StepResult.Ok("Passband found");
    }

    static Task<StepResult> FilterCheck(RunContext run, string failureCode, Func<Passband, bool> good, Func<Passband, FormattableString> describe)
    {
        var filter = run.Readings.Filter ?? throw new InvalidOperationException("The filter has not been swept");
        return Task.FromResult(StepResult.Judge(good(filter), true, failureCode, Text(describe(filter))));
    }

    static StepResult NoAnswer(string to) => StepResult.Bad(FailureCodes.NoResponse, $"The unit did not answer when asked for its {to}");

    static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

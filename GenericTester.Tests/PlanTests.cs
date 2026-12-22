using Contracts;
using GenericTester.Testing;
using Instruments;
using Instruments.Simulated;

namespace GenericTester.Tests;

/// <summary>Both plans, start to finish, against the simulated nest.</summary>
public sealed class PlanTests : IDisposable
{
    static readonly FilterSpec Filter = new(5250, 160, 2.0);
    readonly TestStation station = new();
    readonly SlotInstruments nest = new(1, () => TestStation.Released, flashMilliseconds: 5, replyDelayMilliseconds: 1, random: new Random(1234));

    public void Dispose()
    {
        nest.Dispose();
        station.Dispose();
    }

    async Task<(RunVerdict Verdict, Readings Readings)> Run(Stage stage, DeviceFault fault = DeviceFault.None, bool? boardTested = null, CancellationToken cancel = default)
    {
        nest.InsertDevice(fault, Filter, boardTested ?? stage == Stage.EOL);
        var context = station.Context(nest);
        return (await TestRunner.Run(TestPlans.For(stage), context, station.Log, cancel), context.Readings);
    }

    [Fact]
    public async Task A_good_board_leaves_with_firmware_serial_number_and_key()
    {
        var (verdict, readings) = await Run(Stage.PCBA);

        Assert.Equal(new RunVerdict(Outcome.Passed), verdict);
        Assert.Equal(("TEST0001", TestStation.Released), (readings.SerialNumber, readings.Firmware));
        Assert.Equal(("TEST0001", TestStation.Released), (nest.Device!.SerialNumber, nest.Device.FirmwareVersion));
        Assert.Equal(16, nest.Device.AuthKey.Length);
        Assert.Equal(TestPlans.For(Stage.PCBA).Count, station.Log.Finished.Count);
        Assert.False(nest.Device.Powered);
    }

    [Theory]
    [InlineData(Stage.PCBA, DeviceFault.LowRail1V8, FailureCodes.Rail1V8)]
    [InlineData(Stage.PCBA, DeviceFault.HighCurrent, FailureCodes.Current)]
    [InlineData(Stage.PCBA, DeviceFault.NoResponse, FailureCodes.NoResponse)]
    [InlineData(Stage.PCBA, DeviceFault.BadFlash, FailureCodes.Programming)]
    [InlineData(Stage.PCBA, DeviceFault.HotSensor, FailureCodes.Temperature)]
    [InlineData(Stage.EOL, DeviceFault.FilterDetuned, FailureCodes.CenterFrequency)]
    [InlineData(Stage.EOL, DeviceFault.FilterLossy, FailureCodes.InsertionLoss)]
    [InlineData(Stage.EOL, DeviceFault.NoResponse, FailureCodes.NoResponse)]
    public async Task Each_fault_is_caught_with_its_own_code(Stage stage, DeviceFault fault, string code)
    {
        var (verdict, _) = await Run(stage, fault);
        Assert.Equal(new RunVerdict(Outcome.Failed, code), verdict);
        Assert.False(nest.Device!.Powered);
        Assert.False(nest.Device.ConfigLocked);
    }

    [Fact]
    public async Task Nothing_runs_after_the_first_bad_step()
    {
        await Run(Stage.PCBA, DeviceFault.LowRail1V8);
        Assert.Equal("1.8 V rail", station.Log.Finished[^1].Step);
        Assert.Equal(0, station.Mes.SerialsReserved);
    }

    [Fact]
    public async Task A_board_that_already_has_a_serial_number_keeps_it()
    {
        await Run(Stage.PCBA);
        var context = station.Context(nest);   // same board, straight back in
        var verdict = await TestRunner.Run(TestPlans.For(Stage.PCBA), context, station.Log);

        Assert.Equal(Outcome.Passed, verdict.Outcome);
        Assert.Equal("TEST0001", context.Readings.SerialNumber);
        Assert.Equal(1, station.Mes.SerialsReserved);
        Assert.Equal(2, station.Log.Finished.Count(f => f.Result.Verdict == Verdict.Skipped));   // firmware and serial number
    }

    [Fact]
    public async Task No_serial_number_from_the_MES_fails_the_board()
    {
        station.Mes.Offline = true;
        Assert.Equal(FailureCodes.SerialWrite, (await Run(Stage.PCBA)).Verdict.FailureCode);
        Assert.Equal("", nest.Device!.SerialNumber);
    }

    [Fact]
    public async Task The_secret_key_is_in_neither_the_log_nor_the_traffic_window()
    {
        await Run(Stage.PCBA);
        string key = Convert.ToHexString(nest.Device!.AuthKey);
        Assert.DoesNotContain(key, station.Log.ToString());
        Assert.DoesNotContain(key, nest.TrafficLog);
        Assert.Contains("(key, not shown)", nest.TrafficLog);
    }

    [Fact]
    public async Task A_good_unit_is_measured_and_locked_at_end_of_line()
    {
        var (verdict, readings) = await Run(Stage.EOL);
        Assert.Equal(Outcome.Passed, verdict.Outcome);
        Assert.InRange(readings.Filter!.CenterMHz, 5235, 5265);
        Assert.InRange(readings.Filter.LossDb, 1.0, 2.0);
        Assert.True(readings.Filter.WidthMHz >= 160);
        Assert.True(nest.Device!.ConfigLocked);
    }

    [Fact]
    public async Task End_of_line_turns_away_a_unit_that_skipped_board_test() =>
        Assert.Equal(FailureCodes.NotBoardTested, (await Run(Stage.EOL, boardTested: false)).Verdict.FailureCode);

    [Fact]
    public async Task A_unit_carries_its_serial_number_from_board_test_to_end_of_line()
    {
        await Run(Stage.PCBA);
        Assert.Equal("TEST0001", (await Run(Stage.EOL)).Readings.SerialNumber);
    }

    [Fact]
    public async Task Cancelling_during_a_step_stops_there_and_powers_down()
    {
        using var cancel = new CancellationTokenSource();
        nest.InsertDevice(DeviceFault.None, Filter, boardTested: false);
        TestStep[] plan =
        [
            new("on", (run, _) => { run.Instruments.PowerSupply.SetOutput(true); return Task.FromResult(StepResult.Ok()); }),
            new("long", async (_, token) => { cancel.CancelAfter(20); await Task.Delay(Timeout.Infinite, token); return StepResult.Ok(); }),
            new("never", (_, _) => throw new InvalidOperationException("ran after the cancel")),
        ];
        Assert.Equal(new RunVerdict(Outcome.Cancelled), await TestRunner.Run(plan, station.Context(nest), station.Log, cancel.Token));
        Assert.Equal("on", Assert.Single(station.Log.Finished).Step);
        Assert.False(nest.Device!.Powered);
    }

    [Fact]
    public async Task A_step_that_throws_fails_the_unit()
    {
        TestStep[] plan = [new("broken", (_, _) => throw new IOException("cable fell out"))];
        Assert.Equal(new RunVerdict(Outcome.Failed, FailureCodes.Exception), await TestRunner.Run(plan, station.Context(nest), station.Log));
        Assert.Contains("cable fell out", station.Log.ToString());
    }

    [Fact]
    public void A_product_without_limits_can_not_be_tested()
    {
        var error = Assert.Throws<InvalidOperationException>(() => station.Context(nest, "NO-SUCH-PRODUCT"));
        Assert.Contains("NO-SUCH-PRODUCT", error.Message);
    }
}

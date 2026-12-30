using GenericTester.Screens;
using GenericTester.Testing;
using Contracts;
using Instruments;
using Instruments.Simulated;
using Labels;
using SecsGem;

namespace GenericTester.Tests;

/// <summary>What a slot does with a result once the plan has finished.</summary>
public sealed class SlotStateTests : IDisposable
{
    readonly TestStation station = new();
    readonly SlotRack rack;
    readonly GemEquipment gem = new("127.0.0.1", 1, "TEST", "1", replyTimeoutMilliseconds: 50);   // no host listens there
    readonly SlotState slot;

    public SlotStateTests()
    {
        rack = new SlotRack(1, n => new SlotInstruments(n, () => TestStation.Released, 5, 1, new Random(5)));
        slot = new SlotState(1, true, new StationServices(rack, station.Config, station.Mes, new LabelService(Path.Combine(station.Folder, "Labels")),
            new ReportFiles(station.Settings), gem, station.Quick));
    }

    public void Dispose()
    {
        gem.Dispose();
        rack.Dispose();
        station.Dispose();
    }

    static RunOrder Order(Stage stage, DeviceFault fault = DeviceFault.None, string product = "FEM-5G2") => new(stage, product, "tester", "WO-7", fault);

    [Fact]
    public async Task A_passed_unit_is_uploaded_labelled_and_filed()
    {
        Assert.Equal(Outcome.Passed, await slot.Run(Order(Stage.EOL)));

        var upload = Assert.Single(station.Mes.Uploads);
        Assert.Equal((true, "", "EOL", "GT-FEM-5250", "WO-7", "tester"),
            (upload.Passed, upload.FailureCode, upload.Stage, upload.ProductCode, upload.WorkOrder, upload.Operator));
        Assert.NotNull(upload.InsertionLossDb);
        Assert.Contains(upload.SerialNumber, slot.LabelImage);
        Assert.Contains(upload.SerialNumber, Path.GetFileName(Assert.Single(Directory.GetFiles(Path.Combine(station.Folder, "Reports")))));
        Assert.Equal(slot.StepsPlanned, slot.StepsDone);
        Assert.False(slot.Running);
    }

    [Fact]
    public async Task A_failed_unit_is_uploaded_with_its_code_and_gets_no_label()
    {
        Assert.Equal(Outcome.Failed, await slot.Run(Order(Stage.EOL, DeviceFault.FilterLossy)));
        Assert.Equal(FailureCodes.InsertionLoss, Assert.Single(station.Mes.Uploads).FailureCode);
        Assert.Equal("", slot.LabelImage);
        Assert.Contains("Filter insertion loss too high", slot.Log);
    }

    [Theory]
    [InlineData(DeviceFault.None)]
    [InlineData(DeviceFault.FilterLossy)]   // a bad unit is not a problem with the slot
    public async Task A_run_takes_the_slot_through_setup_and_running_and_back_to_idle(DeviceFault fault)
    {
        await slot.Run(Order(Stage.EOL, fault));
        Assert.Equal([SlotPhase.Idle, SlotPhase.Setup, SlotPhase.Running, SlotPhase.Idle], slot.Machine.EventLog);
    }

    [Fact]
    public async Task A_station_fault_leaves_the_slot_in_alarm_until_the_next_run()
    {
        await slot.Run(Order(Stage.PCBA, product: "NOPE"));
        Assert.Equal(SlotPhase.Alarm, slot.Machine.State);
        await slot.Run(Order(Stage.PCBA));
        Assert.Equal([SlotPhase.Idle, SlotPhase.Setup, SlotPhase.Alarm, SlotPhase.Idle, SlotPhase.Setup, SlotPhase.Running, SlotPhase.Idle], slot.Machine.EventLog);
    }

    [Fact]
    public async Task The_operator_is_told_when_the_MES_did_not_store_the_result()
    {
        station.Mes.Offline = true;
        await slot.Run(Order(Stage.EOL));
        Assert.Contains("NOT STORED", slot.Log);
    }

    [Fact]
    public async Task A_run_the_station_can_not_do_is_a_fault_not_a_failed_unit()
    {
        Assert.Equal(Outcome.Faulted, await slot.Run(Order(Stage.PCBA, product: "NOPE")));
        Assert.Empty(station.Mes.Uploads);
        Assert.Equal(Outcome.Passed, await slot.Run(Order(Stage.PCBA)));   // and the slot still works
    }

    [Fact]
    public async Task A_busy_or_switched_off_slot_does_not_start()
    {
        var first = slot.Run(Order(Stage.PCBA));
        Assert.Null(await slot.Run(Order(Stage.PCBA)));
        Assert.Equal(Outcome.Passed, await first);

        slot.Enabled = false;
        Assert.Null(await slot.Run(Order(Stage.PCBA)));
        Assert.Single(station.Mes.Uploads);
    }
}

using SecsGem;
using static SecsGem.SlotStateEvent;
using static SecsGem.SlotPhase;

namespace GenericTester.Tests;

public class SlotStateMachineTests
{
    [Fact]
    public void A_new_slot_is_idle()
    {
        Assert.Equal(Idle, new SlotStateMachine().State);
    }

    [Theory]
    [InlineData(Idle, Load, Setup)]
    [InlineData(Setup, Start, Running)]
    [InlineData(Running, Finish, Idle)]
    [InlineData(Idle, Fault, Alarm)]
    [InlineData(Setup, Fault, Alarm)]
    [InlineData(Running, Fault, Alarm)]
    [InlineData(Alarm, Reset, Idle)]
    public void An_allowed_event_moves_the_slot(SlotPhase from, SlotStateEvent slotEvent, SlotPhase to)
    {
        var slot = SlotIn(from);
        Assert.True(slot.Handle(slotEvent));
        Assert.Equal(to, slot.State);
    }

    [Theory]
    [InlineData(Idle, new[] { Start, Finish, Reset })]
    [InlineData(Setup, new[] { Load, Finish, Reset })]
    [InlineData(Running, new[] { Load, Start, Reset })]
    [InlineData(Alarm, new[] { Load, Start, Finish, Fault })]
    public void Any_other_event_is_refused_and_changes_nothing(SlotPhase state, SlotStateEvent[] refused)
    {
        var slot = SlotIn(state);
        foreach (var slotEvent in refused)
        {
            Assert.False(slot.Handle(slotEvent), $"{slotEvent} should be refused in {state}");
            Assert.Equal(state, slot.State);
        }
    }

    [Fact]
    public void Event_log_lists_every_state_from_the_start()
    {
        var slot = new SlotStateMachine();
        foreach (var slotEvent in new[] { Load, Start, Fault, Reset }) slot.Handle(slotEvent);
        Assert.Equal([Idle, Setup, Running, Alarm, Idle], slot.EventLog);
    }

    [Fact]
    public void A_refused_event_is_not_in_the_event_log()
    {
        var slot = new SlotStateMachine();
        slot.Handle(Finish);
        Assert.Equal([Idle], slot.EventLog);
    }

    static SlotStateMachine SlotIn(SlotPhase state)
    {
        SlotStateEvent[] steps = state switch { Setup => [Load], Running => [Load, Start], Alarm => [Fault], _ => [] };
        var slot = new SlotStateMachine();
        foreach (var step in steps) slot.Handle(step);
        Assert.Equal(state, slot.State);
        return slot;
    }
}

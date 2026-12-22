using Instruments.Interfaces;

namespace Instruments;

public class SlotRack : ISlotRack, IDisposable
{
    readonly Dictionary<int, ISlotInstruments> slots = new();
    readonly Func<int, ISlotInstruments> build;

    /// <param name="build">Builds one slot's instruments from the current setup.</param>
    public SlotRack(int slotCount, Func<int, ISlotInstruments> build)
    {
        this.build = build;
        for (int slot = 1; slot <= slotCount; slot++)
            slots[slot] = build(slot);
    }

    public IReadOnlyDictionary<int, ISlotInstruments> BySlot => slots;

    public void Rebuild(int slotNumber)
    {
        lock (slots)
        {
            // Build the new one first: if the map is wrong the slot keeps its working instruments.
            var replacement = build(slotNumber);
            (slots[slotNumber] as IDisposable)?.Dispose();
            slots[slotNumber] = replacement;
        }
    }

    public void Dispose()
    {
        foreach (var instruments in slots.Values) (instruments as IDisposable)?.Dispose();
    }
}

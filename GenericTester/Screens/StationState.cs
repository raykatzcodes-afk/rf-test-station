using GenericTester.Testing;

namespace GenericTester.Screens;

/// <summary>
/// The station as its operator sees it: who is logged in, what is being built, and the slots. There is one
/// for the whole app, so every browser that opens the station sees the same thing.
/// </summary>
public sealed class StationState
{
    public StationState(StationServices services, StationSettings settings)
    {
        OperatorId = settings.StartupOperatorId;
        Stage = settings.Stage;
        Products = [.. services.Config.Products.Select(p => p.Name)];
        Product = Products.FirstOrDefault() ?? "";
        Slots = [.. services.Config.Slots.Where(s => services.Rack.BySlot.ContainsKey(s.Number)).Select(s => new SlotState(s.Number, s.Enabled, services))];
    }

    public IReadOnlyList<SlotState> Slots { get; }
    public IReadOnlyList<string> Products { get; }
    public bool AnyRunning => Slots.Any(s => s.Running);

    /// <summary>Empty when nobody is logged in; the station page then asks for an ID.</summary>
    public string OperatorId { get; set; }
    public string WorkOrder { get; set; } = "WO-1001";
    public string Product { get; set; }
    public Stage Stage { get; set; }

    public static bool IsOperatorId(string text) => text.Length is >= 2 and <= 32 && text.All(char.IsAsciiLetterOrDigit);
}

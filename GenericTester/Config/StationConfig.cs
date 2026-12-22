using Instruments;
using Labels;

namespace GenericTester.Config;

public sealed record StationIdentity(string Id, string Line, string Description);

/// <summary>A product and what its filter must measure.</summary>
public sealed record Product(string Name, string Code, string Description,
    double CenterMHz, double CenterToleranceMHz, double MinBandwidthMHz, double MaxLossDb);

/// <summary>What every unit must meet, whatever the product.</summary>
public sealed record UnitLimits(string ReleasedFirmware, int FlashTimeoutMs, int BootWaitMs,
    double MinCurrentMa, double MaxCurrentMa, double MinTemperatureC, double MaxTemperatureC)
{
    /// <summary>Null when the limits make sense, else what is wrong with them.</summary>
    public string? Problem =>
        string.IsNullOrWhiteSpace(ReleasedFirmware) ? "the released firmware version is missing"
        : FlashTimeoutMs < 100 ? "the flash timeout must be at least 100 ms"
        : BootWaitMs < 0 ? "the boot wait can't be negative"
        : MinCurrentMa > MaxCurrentMa ? "the lowest current is above the highest"
        : MinTemperatureC > MaxTemperatureC ? "the lowest temperature is above the highest"
        : null;
}

public sealed record SlotConfig(int Number, bool Enabled, PrinterChoice Printer);

/// <summary>This station's own setup.</summary>
public interface IStationConfig
{
    StationIdentity Identity { get; }
    IReadOnlyList<Product> Products { get; }
    IReadOnlyList<SlotConfig> Slots { get; }
    UnitLimits Limits { get; }

    /// <summary>The slot's instruments that are not simulated.</summary>
    IReadOnlyList<InstrumentConfig> RealInstruments(int slot);

    /// <exception cref="ArgumentException">The limits contradict themselves.</exception>
    void Save(UnitLimits limits);
    void Save(SlotConfig slot);
    /// <summary>Sets one instrument of a slot. A simulated one needs no row, so its row is removed.</summary>
    void Save(int slot, InstrumentConfig instrument);

    /// <summary>Everything above as one JSON document, to compare stations or keep a copy.</summary>
    string ToJson();
}

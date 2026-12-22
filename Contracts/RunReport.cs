namespace Contracts;

/// <summary>What the station sends the MES after a finished run. Serialized to JSON as it stands.</summary>
public sealed record RunReport
{
    public string StationId { get; init; } = "";
    public int Slot { get; init; }
    public string Stage { get; init; } = "";
    public DateTime TestedAtUtc { get; init; }
    public int CycleTimeMs { get; init; }

    public bool Passed { get; init; }
    /// <summary>Empty when the unit passed.</summary>
    public string FailureCode { get; init; } = "";

    public string SerialNumber { get; init; } = "";
    public string ProductCode { get; init; } = "";
    public string FirmwareVersion { get; init; } = "";
    public string WorkOrder { get; init; } = "";
    public string Operator { get; init; } = "";

    // Filter measurements; null at stages that don't sweep the filter
    public double? CenterFrequencyMHz { get; init; }
    public double? InsertionLossDb { get; init; }
    public double? BandwidthMHz { get; init; }
}

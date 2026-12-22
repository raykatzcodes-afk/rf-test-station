using Contracts;

namespace GenericTester.Mes;

public record YieldRow(string StationId, string Stage, DateTime Day, int Tested, int Passed, double YieldPct, double AvgCycleSeconds);

public record ParetoRow(string Stage, string FailureCode, string Description, int Fails);

/// <summary>Where the MES keeps test results and serial counters.</summary>
public interface IMesStore
{
    /// <summary>"MariaDB" or "memory", shown on the dashboard.</summary>
    string Kind { get; }
    /// <returns>False when this run was already stored (a resend).</returns>
    bool AddRun(RunReport result);
    string NextSerialNumber(string productCode);
    IReadOnlyList<YieldRow> GetYield();
    IReadOnlyList<ParetoRow> GetPareto();
    IReadOnlyList<RunReport> GetRecent(int count);
}

using GenericTester.Testing;
using Contracts;

namespace GenericTester.Mes;

/// <summary>Keeps results in memory so the demo runs with no database. Same answers as the MariaDB views, computed with LINQ.</summary>
public class InMemoryMesStore : IMesStore
{
    readonly List<RunReport> results = new();
    readonly Dictionary<string, long> serials = new();

    public string Kind => "memory";

    public bool AddRun(RunReport result)
    {
        lock (results)
        {
            if (results.Any(r => r.StationId == result.StationId && r.Slot == result.Slot && r.TestedAtUtc == result.TestedAtUtc)) return false;
            results.Add(result);
            return true;
        }
    }

    public string NextSerialNumber(string productCode)
    {
        lock (serials)
        {
            serials[productCode] = serials.GetValueOrDefault(productCode) + 1;
            return SerialNumbers.Format(serials[productCode]);
        }
    }

    public IReadOnlyList<YieldRow> GetYield()
    {
        lock (results)
            return results
                .GroupBy(r => (r.StationId, r.Stage, r.TestedAtUtc.Date))
                .Select(g => new YieldRow(g.Key.StationId, g.Key.Stage, g.Key.Date, g.Count(), g.Count(r => r.Passed),
                    Math.Round(100.0 * g.Count(r => r.Passed) / g.Count(), 1), Math.Round(g.Average(r => r.CycleTimeMs) / 1000, 1)))
                .OrderByDescending(y => y.Day).ThenBy(y => y.Stage)
                .ToList();
    }

    public IReadOnlyList<ParetoRow> GetPareto()
    {
        lock (results)
            return results
                .Where(r => !r.Passed)
                .GroupBy(r => (r.Stage, r.FailureCode))
                .Select(g => new ParetoRow(g.Key.Stage, g.Key.FailureCode,
                    FaultCatalog.Descriptions.GetValueOrDefault(g.Key.FailureCode, "(no description)"), g.Count()))
                .OrderByDescending(p => p.Fails).ThenBy(p => p.FailureCode)
                .ToList();
    }

    public IReadOnlyList<RunReport> GetRecent(int count)
    {
        lock (results) return results.OrderByDescending(r => r.TestedAtUtc).Take(count).ToList();
    }
}

public static class SerialNumbers
{
    /// <summary>GT + 7 digits, for example GT0000042.</summary>
    public static string Format(long number) => "GT" + number.ToString("D7");
}

using System.Diagnostics;
using Contracts;

namespace GenericTester.Testing;

/// <summary>Keeps a readable copy of every run on the station, so there is a record even when the MES is down.</summary>
public sealed class ReportFiles(StationSettings settings)
{
    readonly string folder = Path.Combine(settings.DataDirectory, "Reports");

    /// <returns>False when it could not be written.</returns>
    public bool Save(int slot, DateTime startedUtc, string serialNumber, Outcome outcome, string text)
    {
        // Sorts by time; the milliseconds keep quick repeats apart
        string name = $"{startedUtc:yyyy-MM-dd_HHmmss_fff}_slot{slot}_{(serialNumber == "" ? "unserialized" : serialNumber)}_{outcome}.txt";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name), text);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError($"Report {name} not saved: {ex.Message}");
            return false;
        }
    }
}

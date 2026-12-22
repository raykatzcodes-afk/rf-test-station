using System.Text;
using Contracts;
using GenericTester;
using GenericTester.Config;
using GenericTester.Testing;
using Instruments;

namespace GenericTester.Tests;

/// <summary>A throwaway station folder with a fresh setup database.</summary>
public sealed class TestStation : IDisposable
{
    public const string Released = "1.4.2";
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "station-tests-" + Guid.NewGuid().ToString("N"));
    public StationSettings Settings { get; }
    public SqliteStationConfig Config { get; }
    public FakeMes Mes { get; } = new();
    public RunLog Log { get; } = new();
    public RunTimings Quick { get; } = new() { Reply = 500, BetweenTries = 5, Settle = 1 };

    public TestStation(int slots = 1)
    {
        Settings = new StationSettings { DataDirectory = Folder, SlotCount = slots };
        Config = new SqliteStationConfig(Settings);
        Config.Save(Config.Limits with { ReleasedFirmware = Released, FlashTimeoutMs = 2000, BootWaitMs = 1 });
    }

    public RunContext Context(SlotInstruments instruments, string product = "FEM-5G2") => RunContext.For(product, instruments, Config, Mes, Quick);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}

public sealed class FakeMes : IMesGateway
{
    public bool Offline { get; set; }
    public int SerialsReserved { get; private set; }
    public List<RunReport> Uploads { get; } = [];

    public Task<bool> UploadAsync(RunReport report, CancellationToken cancellationToken = default)
    {
        if (!Offline) Uploads.Add(report);
        return Task.FromResult(!Offline);
    }

    public Task<string?> ReserveSerialAsync(string productCode, CancellationToken cancellationToken = default) =>
        Task.FromResult(Offline ? null : $"TEST{++SerialsReserved:D4}");
}

/// <summary>Remembers every step's result.</summary>
public sealed class RunLog : IRunObserver
{
    public List<(string Step, StepResult Result)> Finished { get; } = [];
    public void StepStarted(int index, TestStep step) { }
    public void StepFinished(int index, TestStep step, StepResult result) => Finished.Add((step.Name, result));
    public override string ToString() => string.Join("\n", Finished.Select(f => $"{f.Step}: {f.Result.Verdict} {f.Result.Note}"));
}

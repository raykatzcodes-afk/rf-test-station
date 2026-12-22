using Contracts;
using GenericTester.Mes;
using GenericTester.Testing;

namespace GenericTester.Tests;

public class MesStoreTests
{
    static RunReport Result(int slot, bool passed, string code, DateTime at) => new()
    {
        StationId = "S1", Slot = slot, Stage = "EOL", SerialNumber = "GT" + at.Ticks, ProductCode = "P", Operator = "op",
        FirmwareVersion = "1.4.2", Passed = passed, FailureCode = code, CycleTimeMs = 2000, TestedAtUtc = at,
    };

    [Fact]
    public void Mes_store_ignores_a_resent_result_and_works_out_yield_and_pareto()
    {
        var store = new InMemoryMesStore();
        var day = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        Assert.True(store.AddRun(Result(1, true, "", day)));
        Assert.False(store.AddRun(Result(1, true, "", day)));                  // same station, slot, time: a resend
        Assert.True(store.AddRun(Result(2, true, "", day)));                   // other slot, same time: a new run
        Assert.True(store.AddRun(Result(1, false, FailureCodes.InsertionLoss, day.AddMinutes(1))));
        Assert.True(store.AddRun(Result(1, false, FailureCodes.InsertionLoss, day.AddMinutes(2))));
        Assert.True(store.AddRun(Result(1, false, FailureCodes.Bandwidth, day.AddMinutes(3))));

        var yield = Assert.Single(store.GetYield());
        Assert.Equal((5, 2, 40.0), (yield.Tested, yield.Passed, yield.YieldPct));

        var pareto = store.GetPareto();
        Assert.Equal(new[] { FailureCodes.InsertionLoss, FailureCodes.Bandwidth }, pareto.Select(p => p.FailureCode));
        Assert.Equal(2, pareto[0].Fails);
        Assert.Equal("Filter insertion loss too high", pareto[0].Description);
    }

    [Fact]
    public void Mes_store_never_issues_the_same_serial_number_twice()
    {
        var store = new InMemoryMesStore();
        var issued = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 500, _ => issued.Add(store.NextSerialNumber("P")));
        Assert.Equal(500, issued.Distinct().Count());
        Assert.Equal("GT0000501", store.NextSerialNumber("P"));
    }
}

using Contracts;

namespace GenericTester.Mes;

/// <summary>
/// A small stand-in for the factory's MES web service, hosted in this app so the demo is one process.
/// The station only ever reaches it over HTTP (MesClient) and SECS/GEM, the same as a real one.
/// </summary>
public static class MesEndpoints
{
    public static void MapMes(this WebApplication app)
    {
        app.MapGet("/api/health", (IMesStore store) => Results.Ok(new { status = "ok", store = store.Kind }));

        app.MapPost("/api/mes/testlog", (RunReport result, IMesStore store) =>
        {
            if (string.IsNullOrWhiteSpace(result.StationId) || string.IsNullOrWhiteSpace(result.Stage) || result.TestedAtUtc == default)
                return Results.BadRequest(new { error = "stationId, stage and testedAtUtc are required" });
            if (!result.Passed && string.IsNullOrWhiteSpace(result.FailureCode))
                return Results.BadRequest(new { error = "a failed result needs a failureCode" });
            bool stored = store.AddRun(result);
            return Results.Ok(new { stored });
        });

        app.MapPost("/api/mes/serial/next", (string productCode, IMesStore store) =>
            string.IsNullOrWhiteSpace(productCode) || productCode.Length > 32
                ? Results.BadRequest(new { error = "productCode is required" })
                : Results.Ok(new { serialNumber = store.NextSerialNumber(productCode) }));

        app.MapGet("/api/mes/yield", (IMesStore store) => store.GetYield());
        app.MapGet("/api/mes/pareto", (IMesStore store) => store.GetPareto());
        app.MapGet("/api/mes/testlog", (IMesStore store, int? count) => store.GetRecent(Math.Clamp(count ?? 20, 1, 200)));
    }
}

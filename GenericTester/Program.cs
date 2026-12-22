using Contracts;
using GenericTester;
using GenericTester.Config;
using GenericTester.Mes;
using GenericTester.Screens;
using GenericTester.Testing;
using Instruments;
using Instruments.Interfaces;
using Instruments.Simulated;
using Labels;
using MesClient;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using SecsGem;

var builder = WebApplication.CreateBuilder(args);

// Serve Blazor's script and the scoped CSS when run straight from the build output in any
// environment, not only Development. A published app has the files in wwwroot and ignores this.
builder.WebHost.UseStaticWebAssets();

var settings = builder.Configuration.GetSection("Station").Get<StationSettings>() ?? new StationSettings();
settings.DataDirectory = Path.GetFullPath(settings.DataDirectory, builder.Environment.ContentRootPath);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// The station's own setup, and the instruments it describes
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<IStationConfig, SqliteStationConfig>();
builder.Services.AddSingleton<ISlotRack>(services =>
{
    var config = services.GetRequiredService<IStationConfig>();
    // A slot's instruments are simulated unless its setup names a real one. The simulated programmer
    // writes whatever version is released at the time.
    return new SlotRack(settings.SlotCount, slot => new SlotInstruments(slot, () => config.Limits.ReleasedFirmware,
        settings.SimulatedFlashMilliseconds, map: config.RealInstruments(slot)));
});

// Where results go: the MES, the factory host, labels, report files. The MES address is filled in once
// the server is listening, because by default the MES is the stub inside this same process.
var mesHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
builder.Services.AddSingleton<IMesGateway>(new HttpMesGateway(mesHttp));
builder.Services.AddSingleton(new GemEquipment("127.0.0.1", settings.GemPort, "GENERICTESTER", "1.0.0"));
builder.Services.AddSingleton(new LabelService(Path.Combine(settings.DataDirectory, "Labels")));
builder.Services.AddSingleton<ReportFiles>();

builder.Services.AddSingleton<RunTimings>();
builder.Services.AddSingleton<StationServices>();
builder.Services.AddSingleton<StationState>();

// The MES stub's side: its result store and its SECS/GEM host.
IMesStore mesStore;
if (string.IsNullOrWhiteSpace(settings.MesConnectionString))
{
    mesStore = new InMemoryMesStore();
}
else
{
    var mariaDb = new MariaDbMesStore(settings.MesConnectionString);
    mariaDb.Migrate(Path.Combine(AppContext.BaseDirectory, "Mes", "Migrations"), TimeSpan.FromSeconds(60));
    mesStore = mariaDb;
}
builder.Services.AddSingleton(mesStore);
builder.Services.AddSingleton(new GemHost(settings.GemPort));

var app = builder.Build();

app.Services.GetRequiredService<GemHost>().Start();

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapMes();

// Runs one slot with no screen, for scripts and the CI smoke test: POST /api/station/slots/1/run?stage=PCBA&fault=None
app.MapPost("/api/station/slots/{slot:int}/run", async (int slot, StationState station, string stage = "PCBA", string fault = "None", string? product = null) =>
{
    if (station.Slots.FirstOrDefault(s => s.SlotNumber == slot) is not { } target) return Results.NotFound(new { error = $"no slot {slot}" });
    if (!TryName(stage, out Stage chosenStage)) return Results.BadRequest(new { error = "stage is PCBA or EOL" });
    if (!TryName(fault, out DeviceFault chosenFault)) return Results.BadRequest(new { error = "fault is one of " + string.Join(", ", Enum.GetNames<DeviceFault>()) });
    product ??= station.Product;
    if (!station.Products.Contains(product)) return Results.BadRequest(new { error = "product is one of " + string.Join(", ", station.Products) });

    var outcome = await target.Run(new RunOrder(chosenStage, product, "API", station.WorkOrder, chosenFault));
    return outcome is null
        ? Results.Conflict(new { error = $"slot {slot} is busy or switched off" })
        : Results.Ok(new { outcome = outcome.ToString(), target.FailureCode, target.Readings });
});

// Enum.TryParse also accepts numbers, which would let ?stage=7 through
static bool TryName<T>(string text, out T value) where T : struct, Enum => Enum.TryParse(text, true, out value) && Enum.IsDefined(value);

app.Lifetime.ApplicationStarted.Register(() =>
{
    string address = settings.MesBaseUrl;
    if (string.IsNullOrWhiteSpace(address))
    {
        // No outside MES configured: talk to the stub in this process, on whatever port we were given.
        var own = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses
            .First().Replace("+", "localhost").Replace("*", "localhost").Replace("[::]", "localhost").Replace("0.0.0.0", "localhost"));
        address = "http://localhost:" + own.Port;
    }
    mesHttp.BaseAddress = new Uri(address.TrimEnd('/') + "/");
});

app.Run();

using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Contracts;

namespace MesClient;

/// <summary>The MES over REST and JSON.</summary>
/// <param name="http">Shared client whose base address is the MES.</param>
public sealed class HttpMesGateway(HttpClient http) : IMesGateway
{
    sealed record ReservedSerial(string? SerialNumber);

    public Task<bool> UploadAsync(RunReport report, CancellationToken cancellationToken = default) =>
        Attempt("upload of the run", async () =>
        {
            using var response = await http.PostAsJsonAsync("api/mes/testlog", report, cancellationToken);
            response.EnsureSuccessStatusCode();
            return true;
        }, cancellationToken);

    public Task<string?> ReserveSerialAsync(string productCode, CancellationToken cancellationToken = default) =>
        Attempt("serial number request", async () =>
        {
            using var response = await http.PostAsync("api/mes/serial/next?productCode=" + Uri.EscapeDataString(productCode), null, cancellationToken);
            response.EnsureSuccessStatusCode();
            var reserved = await response.Content.ReadFromJsonAsync<ReservedSerial>(cancellationToken);
            return string.IsNullOrWhiteSpace(reserved?.SerialNumber) ? null : reserved.SerialNumber;
        }, cancellationToken);

    /// <summary>Turns "the MES is unreachable, slow or talking nonsense" into a default value. A real cancel still throws.</summary>
    static async Task<T?> Attempt<T>(string what, Func<Task<T?>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            Trace.TraceError($"MES {what} failed: {ex.Message}");
            return default;
        }
    }
}

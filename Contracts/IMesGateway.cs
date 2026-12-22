namespace Contracts;

/// <summary>Everything the station asks of the factory's MES. Neither call throws when the MES is down.</summary>
public interface IMesGateway
{
    /// <returns>False when the MES did not confirm it stored the run.</returns>
    Task<bool> UploadAsync(RunReport report, CancellationToken cancellationToken = default);

    /// <summary>Reserves a serial number. The MES owns the counter, so two stations never get the same one.</summary>
    /// <returns>Null when the MES gave none.</returns>
    Task<string?> ReserveSerialAsync(string productCode, CancellationToken cancellationToken = default);
}

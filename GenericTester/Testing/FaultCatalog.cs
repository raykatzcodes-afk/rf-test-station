namespace GenericTester.Testing;

/// <summary>
/// Failure code → text shown to the operator. The only copy in the code; start-up also puts it in the
/// MES database, so reports there can show it.
/// </summary>
public static class FaultCatalog
{
    public static string Describe(string failureCode) => Descriptions.GetValueOrDefault(failureCode, "Unknown failure code");

    public static readonly IReadOnlyDictionary<string, string> Descriptions = new Dictionary<string, string>
    {
        [FailureCodes.SelfTest] = "Fixture self-test failed: an instrument did not answer",
        [FailureCodes.Current] = "Supply current outside limits",
        [FailureCodes.Rail1V8] = "1.8 V rail outside limits",
        [FailureCodes.Rail3V3] = "3.3 V rail outside limits",
        [FailureCodes.Programming] = "Firmware programming failed",
        [FailureCodes.FirmwareRecheck] = "Firmware version wrong after programming",
        [FailureCodes.NoResponse] = "Device did not answer on the test port",
        [FailureCodes.SerialWrite] = "Serial number could not be written",
        [FailureCodes.SerialVerify] = "Serial number read back does not match",
        [FailureCodes.AuthKeyCreate] = "Device did not create its key",
        [FailureCodes.AuthKeyHash] = "Key hash from the device does not match",
        [FailureCodes.Temperature] = "Temperature sensor reading outside limits",
        [FailureCodes.NotBoardTested] = "Unit has no serial number: not board tested",
        [FailureCodes.FirmwareMismatch] = "Firmware version is not the released one",
        [FailureCodes.SweepFailed] = "RF sweep found no passband",
        [FailureCodes.InsertionLoss] = "Filter insertion loss too high",
        [FailureCodes.CenterFrequency] = "Filter centre frequency out of tolerance",
        [FailureCodes.Bandwidth] = "Filter passband too narrow",
        [FailureCodes.ConfigLock] = "Configuration lock was refused",
        [FailureCodes.Exception] = "Unexpected software error during the test",
    };
}

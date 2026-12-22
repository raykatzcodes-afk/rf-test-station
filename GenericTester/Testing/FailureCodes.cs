namespace GenericTester.Testing;

/// <summary>Failure codes reported to the MES. The text for each is in <see cref="FaultCatalog"/>.</summary>
public static class FailureCodes
{
    public const string SelfTest = "4001";
    public const string Current = "4002";
    public const string Rail1V8 = "4003";
    public const string Rail3V3 = "4004";
    public const string Programming = "4005";
    public const string FirmwareRecheck = "4006";
    public const string NoResponse = "4007";
    public const string SerialWrite = "4008";
    public const string SerialVerify = "4009";
    public const string AuthKeyCreate = "4010";
    public const string AuthKeyHash = "4011";
    public const string Temperature = "4012";
    public const string NotBoardTested = "4101";
    public const string FirmwareMismatch = "4102";
    public const string SweepFailed = "4103";
    public const string InsertionLoss = "4104";
    public const string CenterFrequency = "4105";
    public const string Bandwidth = "4106";
    public const string ConfigLock = "4107";
    public const string Exception = "4999";
}

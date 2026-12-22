namespace GenericTester;

/// <summary>Station settings from appsettings.json ("Station" section) or environment variables (Station__StationId=...).</summary>
public class StationSettings
{
    /// <summary>The stage selected at start-up. Operators can still switch stage in this demo.</summary>
    public Testing.Stage Stage { get; set; } = Testing.Stage.PCBA;
    public int SlotCount { get; set; } = 2;
    /// <summary>Folder for the config database, logs, labels and XML exports.</summary>
    public string DataDirectory { get; set; } = "data";
    /// <summary>Base address of the MES web service. Empty = this app's own built-in MES stub.</summary>
    public string MesBaseUrl { get; set; } = "";
    /// <summary>MariaDB connection string for the MES stub's results. Empty = keep results in memory.</summary>
    public string MesConnectionString { get; set; } = "";
    /// <summary>host:port of a Pico W fixture controller for slot 1. Only used when the station database is first created; after that, use Setup.</summary>
    public string Slot1PicoAddress { get; set; } = "";
    /// <summary>Operator already logged in at start-up. Empty = the login box shows first. Set only for design previews (appsettings.VSMicro.json).</summary>
    public string StartupOperatorId { get; set; } = "";
    public int GemPort { get; set; } = 5000;
    /// <summary>How long the simulated programmer takes to flash, in ms.</summary>
    public int SimulatedFlashMilliseconds { get; set; } = 1500;
}

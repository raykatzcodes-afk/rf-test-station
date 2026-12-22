namespace GenericTester.Testing;

public enum Stage
{
    /// <summary>Bare board: power, firmware, serial number, key, sensor.</summary>
    PCBA,
    /// <summary>Finished unit: identity, RF filter, lock, label.</summary>
    EOL,
}

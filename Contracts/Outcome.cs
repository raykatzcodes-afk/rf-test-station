namespace Contracts;

/// <summary>How a test run ended.</summary>
public enum Outcome
{
    Passed,
    Failed,
    /// <summary>The operator stopped it. Says nothing about the unit.</summary>
    Cancelled,
    /// <summary>The station itself could not carry out the run (for example, no limits for the product).</summary>
    Faulted,
}

namespace GenericTester.Testing;

public enum Verdict
{
    Ok,
    /// <summary>Nothing to do for this unit.</summary>
    Skipped,
    /// <summary>Measured but not judged, because the reading is not of the unit (a real instrument beside a simulated unit).</summary>
    LoggedOnly,
    Bad,
}

/// <summary>What one step concluded. The run stops at the first <see cref="Verdict.Bad"/>.</summary>
/// <param name="Note">Shown to the operator and kept in the report.</param>
/// <param name="FailureCode">Set only when bad.</param>
public sealed record StepResult(Verdict Verdict, string Note, string FailureCode = "")
{
    public static StepResult Ok(string note = "") => new(Verdict.Ok, note);
    public static StepResult Skip(string why) => new(Verdict.Skipped, why);
    public static StepResult Bad(string failureCode, string note) => new(Verdict.Bad, note, failureCode);

    /// <summary>Judges a reading, unless it isn't a reading of the unit.</summary>
    public static StepResult Judge(bool good, bool isOfUnit, string failureCode, string note) =>
        !isOfUnit ? new(Verdict.LoggedOnly, note) : good ? Ok(note) : Bad(failureCode, note);
}

/// <summary>One line of a test plan.</summary>
public sealed record TestStep(string Name, Func<RunContext, CancellationToken, Task<StepResult>> Run);

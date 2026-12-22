using System.Diagnostics;
using Contracts;
using Instruments.Interfaces;
using Instruments.Simulated;

namespace GenericTester.Testing;

/// <summary>Follows a run as it happens. Called from worker threads.</summary>
public interface IRunObserver
{
    void StepStarted(int index, TestStep step);
    void StepFinished(int index, TestStep step, StepResult result);
}

public sealed record RunVerdict(Outcome Outcome, string FailureCode = "");

/// <summary>Works through a plan in order until it ends, a step goes bad, or the operator cancels.</summary>
public static class TestRunner
{
    public static async Task<RunVerdict> Run(IReadOnlyList<TestStep> plan, RunContext context, IRunObserver observer, CancellationToken cancellationToken = default)
    {
        try
        {
            for (int i = 0; i < plan.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                observer.StepStarted(i, plan[i]);
                var result = await RunStep(plan[i], context, cancellationToken);
                observer.StepFinished(i, plan[i], result);
                if (result.Verdict == Verdict.Bad) return new RunVerdict(Outcome.Failed, result.FailureCode);
            }
            return new RunVerdict(Outcome.Passed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new RunVerdict(Outcome.Cancelled);
        }
        finally
        {
            // However the run ended, the next person to touch the nest finds it dead.
            await Blocking.Run(() => MakeSafe(context.Instruments));
        }
    }

    /// <summary>A step that throws has failed to show the unit is good, so the unit fails.</summary>
    static async Task<StepResult> RunStep(TestStep step, RunContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await step.Run(context, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Trace.TraceError($"Step '{step.Name}' threw: {ex}");
            return StepResult.Bad(FailureCodes.Exception, "Station error: " + ex.Message);
        }
    }

    static void MakeSafe(ISlotInstruments instruments)
    {
        // Each on its own: a supply that has stopped answering must not leave the rail switches closed.
        Action[] actions =
        [
            () => instruments.PowerSupply.SetOutput(false),
            () => instruments.FixtureIo.SetSwitch(SimulatedFixtureIo.Rail1V8Switch, false),
            () => instruments.FixtureIo.SetSwitch(SimulatedFixtureIo.Rail3V3Switch, false),
        ];
        foreach (var action in actions)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Trace.TraceError("Could not make the nest safe: " + ex.Message);
            }
        }
    }
}

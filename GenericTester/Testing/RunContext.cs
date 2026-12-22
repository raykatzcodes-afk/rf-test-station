using Contracts;
using GenericTester.Config;
using Instruments.Interfaces;

namespace GenericTester.Testing;

/// <summary>Everything a step may use. Built once per run, so the limits can't change halfway through one.</summary>
public sealed record RunContext(ISlotInstruments Instruments, Product Product, UnitLimits Limits, IMesGateway Mes, RunTimings Timings)
{
    public UnitPort Unit { get; } = new(Instruments, Timings);
    public Readings Readings { get; } = new();

    /// <summary>Reads the limits for a run. There is no default: with no limits, every unit would pass.</summary>
    /// <exception cref="InvalidOperationException">The station has no usable limits for this product.</exception>
    public static RunContext For(string productName, ISlotInstruments instruments, IStationConfig config, IMesGateway mes, RunTimings timings)
    {
        var product = config.Products.FirstOrDefault(p => p.Name == productName)
            ?? throw new InvalidOperationException($"No test limits for product '{productName}'");
        var limits = config.Limits;
        if (limits.Problem is { } problem) throw new InvalidOperationException("Can't test: " + problem);
        return new RunContext(instruments, product, limits, mes, timings);
    }
}

/// <summary>What the steps have learned about the unit so far. Later steps, the screen and the MES report read it.</summary>
public sealed class Readings
{
    public string SerialNumber { get; set; } = "";
    public string Firmware { get; set; } = "";
    public double? CurrentMa { get; set; }
    public double? TemperatureC { get; set; }
    public Passband? Filter { get; set; }
}

/// <summary>Waits, in milliseconds. Tests shorten them.</summary>
public sealed record RunTimings
{
    /// <summary>How long one try waits for the unit's answer.</summary>
    public int Reply { get; init; } = 1000;
    public int BetweenTries { get; init; } = 250;
    /// <summary>After switching the supply off or a rail switch on, before trusting a reading.</summary>
    public int Settle { get; init; } = 100;
}

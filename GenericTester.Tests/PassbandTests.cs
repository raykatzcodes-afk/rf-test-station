using GenericTester.Testing;

namespace GenericTester.Tests;

public class PassbandTests
{
    const double StartHz = 4900e6, StopHz = 5600e6;

    static double[] Trace(int points, Func<double, double> dbAtMHz) =>
        [.. Enumerable.Range(0, points).Select(i => dbAtMHz((StartHz + (StopHz - StartHz) * i / (points - 1)) / 1e6))];

    [Theory]
    [InlineData(701)]
    [InlineData(101)]   // coarse: the edges fall between points
    public void Reads_loss_centre_and_width_off_an_ideal_filter(int points)
    {
        // Third-order response: 1.5 dB loss, 5250 MHz, 170 MHz between its -3 dB points
        var band = Passband.Find(Trace(points, mhz => -1.5 - 10 * Math.Log10(1 + Math.Pow((mhz - 5250) / 85, 6))), StartHz, StopHz);
        Assert.NotNull(band);
        Assert.Equal(1.5, band.LossDb, 2);
        Assert.Equal(5250, band.CenterMHz, 1.0);
        Assert.Equal(170, band.WidthMHz, 1.0);
    }

    [Fact]
    public void A_flat_trace_has_no_passband() => Assert.Null(Passband.Find(Trace(101, _ => -90), StartHz, StopHz));

    [Fact]
    public void A_filter_that_runs_off_the_edge_of_the_sweep_has_no_passband() =>
        Assert.Null(Passband.Find(Trace(101, mhz => mhz < 5000 ? -1 : -60), StartHz, StopHz));
}

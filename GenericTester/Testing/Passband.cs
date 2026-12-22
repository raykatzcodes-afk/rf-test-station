namespace GenericTester.Testing;

/// <summary>A bandpass filter's response, read off a network analyzer trace.</summary>
/// <param name="LossDb">Loss at the strongest point.</param>
/// <param name="CenterMHz">Midway between the two edges.</param>
/// <param name="WidthMHz">Between the points 3 dB below the strongest.</param>
public sealed record Passband(double LossDb, double CenterMHz, double WidthMHz)
{
    const double EdgeDb = 3;

    /// <returns>Null when the trace doesn't fall 3 dB on both sides, so there is no passband in view.</returns>
    public static Passband? Find(IReadOnlyList<double> s21Db, double startHz, double stopHz)
    {
        if (s21Db.Count < 3) return null;
        double top = s21Db.Max();
        int peak = s21Db.ToList().IndexOf(top);

        if (Edge(s21Db, peak, -1, top - EdgeDb) is not { } low || Edge(s21Db, peak, +1, top - EdgeDb) is not { } high) return null;
        double mhzPerPoint = (stopHz - startHz) / (s21Db.Count - 1) / 1e6;
        return new Passband(-top, startHz / 1e6 + (low + high) / 2 * mhzPerPoint, (high - low) * mhzPerPoint);
    }

    /// <summary>Walks away from the peak to where the trace crosses the level, as a fractional point number.</summary>
    static double? Edge(IReadOnlyList<double> trace, int from, int direction, double level)
    {
        for (int i = from + direction; i >= 0 && i < trace.Count; i += direction)
        {
            if (trace[i] > level) continue;
            double inside = trace[i - direction];
            // The crossing lies between this point and the one before it
            return i - direction * (level - trace[i]) / (inside - trace[i]);
        }
        return null;
    }
}

namespace Instruments;

/// <summary>One digital input over one frame.</summary>
/// <param name="HighPercent">Share of samples that read 1.</param>
/// <param name="Edges">How many times it changed, counting a change from the frame before.</param>
/// <param name="Trace">The frame in <see cref="LiveFrameBuilder.TracePoints"/> steps: '0', '1', or 'x' where it changed within the step.</param>
public record LogicLine(double HighPercent, int Edges, string Trace);

/// <summary>A short stretch of a live measurement.</summary>
/// <param name="NoiseMa">RMS noise: the standard deviation of the current within the frame.</param>
public record LiveFrame(int Samples, double AverageMa, double MinMa, double MaxMa, double NoiseMa, IReadOnlyList<LogicLine> Lines);

/// <summary>A supply that can stream what it measures.</summary>
public interface ILiveSupply
{
    /// <summary>Digital inputs in each frame.</summary>
    const int LineCount = 8;
    const int SamplesPerSecond = 100_000;

    /// <summary>Measures until cancelled, calling back for each frame. Blocks, and holds the instrument, the whole time.</summary>
    void Stream(int frameMilliseconds, Action<LiveFrame> onFrame, CancellationToken cancellationToken);
}

/// <summary>Collects samples (current plus 8 logic bits) into frames.</summary>
public sealed class LiveFrameBuilder
{
    public const int TracePoints = 200;
    readonly byte[] bits;
    int count;
    int previousBits = -1;
    double mean, squares, min, max;

    public LiveFrameBuilder(int samplesPerFrame)
    {
        if (samplesPerFrame < TracePoints) throw new ArgumentOutOfRangeException(nameof(samplesPerFrame));
        bits = new byte[samplesPerFrame];
    }

    /// <summary>Adds one sample. Returns the finished frame when this sample completes one, else null.</summary>
    public LiveFrame? Add(double milliamps, byte logicBits)
    {
        if (count == 0) (mean, squares, min, max) = (0, 0, double.MaxValue, double.MinValue);
        // Welford's running variance: exact even when the noise is tiny next to the current
        double delta = milliamps - mean;
        mean += delta / (count + 1);
        squares += delta * (milliamps - mean);
        min = Math.Min(min, milliamps);
        max = Math.Max(max, milliamps);
        bits[count++] = logicBits;
        if (count < bits.Length) return null;

        var lines = new LogicLine[ILiveSupply.LineCount];
        for (int line = 0; line < lines.Length; line++) lines[line] = BuildLine(line);
        previousBits = bits[^1];
        count = 0;
        return new LiveFrame(bits.Length, mean, min, max, Math.Sqrt(squares / bits.Length), lines);
    }

    LogicLine BuildLine(int line)
    {
        int high = 0, edges = 0;
        int last = previousBits < 0 ? (bits[0] >> line) & 1 : (previousBits >> line) & 1;
        var trace = new char[TracePoints];
        for (int point = 0; point < TracePoints; point++)
        {
            int from = (int)((long)point * bits.Length / TracePoints), to = (int)((long)(point + 1) * bits.Length / TracePoints);
            int highHere = 0;
            for (int n = from; n < to; n++)
            {
                int level = (bits[n] >> line) & 1;
                highHere += level;
                if (level != last) edges++;
                last = level;
            }
            high += highHere;
            trace[point] = highHere == 0 ? '0' : highHere == to - from ? '1' : 'x';
        }
        return new LogicLine(100.0 * high / bits.Length, edges, new string(trace));
    }
}

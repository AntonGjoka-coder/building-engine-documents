using BuildingEngine.Scale.Input;

namespace BuildingEngine.Scale.Reading;

/// <summary>A written dimension measured against the line it labels.</summary>
/// <param name="Text">The number as written.</param>
/// <param name="DrawnLengthPoints">Length of the line it sits beside, in points.</param>
/// <param name="ValueMeters">The reading (m, cm or mm) that fits the ratio being checked best.</param>
/// <param name="ImpliedRatio">The scale that reading gives the line.</param>
/// <param name="Agrees">True when the implied ratio is within <see cref="DimensionMatcher.Tolerance"/> of the ratio checked.</param>
/// <param name="FittingRatios">Every common ratio this dimension fits within the tolerance, in any reading.</param>
public sealed record DimensionCheck(string Text, double DrawnLengthPoints, double ValueMeters, double ImpliedRatio, bool Agrees, IReadOnlyList<int> FittingRatios);

/// <summary>
/// Pairs each number on the page with the nearest line it sits beside (parallel to it, within a few letter heights,
/// within the line's extent) and checks the line's length against the number at a ratio. Copied from BluepriceAPI's
/// <c>ScaleResolver.CheckDimensions</c> (main 68e9b8c); letters a rotated page gives one by one are joined first.
/// </summary>
public static class DimensionMatcher
{
    /// <summary>A dimension agrees with a ratio when its line measures within 1% of the written value.</summary>
    public const double Tolerance = 0.01;

    public static IReadOnlyList<DimensionCheck> Check(VectorPage page, int ratio)
    {
        ArgumentNullException.ThrowIfNull(page);
        var checks = new List<DimensionCheck>();
        foreach (var text in TextLines.Words(page.Texts))
        {
            if (DimensionText.Meters(text.Text) is not { } meters || NearestParallelSegment(page.Segments, text) is not { } segment)
            {
                continue;
            }

            var drawnMeters = segment.Length * DrawingMath.MillimetersPerPoint / 1000;
            var best = meters.Select(m => (Meters: m, Ratio: m / drawnMeters)).MinBy(c => Math.Abs((c.Ratio / ratio) - 1));
            var fitting = ScaleNotes.CommonRatios.Order().Where(r => meters.Any(m => Math.Abs((m / drawnMeters / r) - 1) <= Tolerance)).ToList();
            checks.Add(new DimensionCheck(text.Text, segment.Length, best.Meters, best.Ratio, Math.Abs((best.Ratio / ratio) - 1) <= Tolerance, fitting));
        }

        return checks;
    }

    /// <summary>The line a number labels: parallel to it, beside it within 2.5 letter heights, and as long as the number at least.</summary>
    public static Segment? NearestParallelSegment(IReadOnlyList<Segment> segments, TextRun text)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(text);
        var maxDistance = Math.Max(text.Thickness, 2) * 2.5;
        Segment? best = null;
        var bestDistance = double.MaxValue;
        foreach (var s in segments)
        {
            if (s.IsCurve || s.IsFilled || s.Length < text.Extent || DrawingMath.AngleDifference(s.Angle, text.Angle) > 3)
            {
                continue;
            }

            var (along, across) = Project(s, text.CenterX, text.CenterY);
            if (along < 0 || along > 1 || across > maxDistance)
            {
                continue;
            }

            if (across < bestDistance - 0.01 || (Math.Abs(across - bestDistance) <= 0.01 && s.Length > best!.Value.Length))
            {
                best = s;
                bestDistance = across;
            }
        }

        return best;
    }

    /// <summary>Position of a point along a segment (0 to 1 inside it) and its distance from the segment's line.</summary>
    private static (double Along, double Across) Project(Segment s, double x, double y)
    {
        var dx = s.X2 - s.X1;
        var dy = s.Y2 - s.Y1;
        var lengthSquared = (dx * dx) + (dy * dy);
        var t = (((x - s.X1) * dx) + ((y - s.Y1) * dy)) / lengthSquared;
        var across = Math.Abs(((x - s.X1) * dy) - ((y - s.Y1) * dx)) / Math.Sqrt(lengthSquared);
        return (t, across);
    }
}

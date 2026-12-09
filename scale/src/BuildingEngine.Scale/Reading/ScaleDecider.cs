using System.Globalization;
using BuildingEngine.Scale.Input;

namespace BuildingEngine.Scale.Reading;

public enum ScaleOutcome
{
    /// <summary>A scale note and the drawn dimensions agree. Real-world measurements may be taken.</summary>
    Established,

    /// <summary>No trustworthy scale. Real-world measurements are withheld until a person confirms or calibrates the page.</summary>
    Unresolved,
}

/// <summary>A page's scale with the evidence for it.</summary>
public sealed record ScaleResolution(ScaleOutcome Outcome, int? Ratio, IReadOnlyList<int> NoteRatios, IReadOnlyList<DimensionCheck> Dimensions, string? Issue)
{
    /// <summary>When unresolved but many dimensions agree on one other ratio: that ratio, for a person to confirm. Never applied.</summary>
    public int? SuggestedRatio { get; init; }

    /// <summary>How many written dimensions agree with <see cref="SuggestedRatio"/>.</summary>
    public int SuggestedAgreeing { get; init; }

    /// <summary>Metres in the world per point on the page, or null when the scale is not established.</summary>
    public double? MetersPerPoint => Outcome == ScaleOutcome.Established && Ratio is { } r ? r * DrawingMath.MillimetersPerPoint / 1000 : null;
}

/// <summary>
/// Decides a page's scale from two independent sources, the scale note and the written dimensions. It is established
/// only when the page has one note, at least <see cref="MinAgreeingDimensions"/> dimensions agree with it, and no other
/// scale is favoured by more dimensions (a sheet printed at another size keeps its "1:100" note while every dimension
/// says 1:50). Otherwise it is unresolved, with the reason, and with a suggested ratio when the evidence for one is
/// strong. A scale is never assumed. Copied from BluepriceAPI's <c>ScaleResolver.Resolve</c> (main 68e9b8c).
/// </summary>
public static class ScaleDecider
{
    public const int MinAgreeingDimensions = 2;

    /// <summary>Fewest agreeing dimensions, and share of those checked, for another ratio to be offered to a person.</summary>
    public const int MinSuggestionAgreeing = 10;

    public const double MinSuggestionShare = 0.1;

    public static ScaleResolution Resolve(VectorPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var notes = ScaleNotes.Find(page);
        if (notes.Count == 0)
        {
            return new ScaleResolution(ScaleOutcome.Unresolved, null, notes, [], "No scale note (for example \"1:100\") was found on the page.");
        }

        if (notes.Count > 1)
        {
            // Several drawings at different scales share the sheet; each needs its own viewport, which is not detected yet.
            return new ScaleResolution(ScaleOutcome.Unresolved, null, notes, [],
                "The page has more than one scale (" + string.Join(", ", notes.Select(n => "1:" + n.ToString(CultureInfo.InvariantCulture))) + ").");
        }

        var ratio = notes[0];
        return Decide(ratio, notes, DimensionMatcher.Check(page, ratio));
    }

    /// <summary>The decision for one scale note and the dimensions checked against it.</summary>
    public static ScaleResolution Decide(int ratio, IReadOnlyList<int> notes, IReadOnlyList<DimensionCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(checks);
        var agreeing = checks.Count(c => c.Agrees);
        var (rival, rivalAgreeing) = StrongestRival(checks, ratio);
        if (agreeing >= MinAgreeingDimensions && rivalAgreeing <= agreeing)
        {
            return new ScaleResolution(ScaleOutcome.Established, ratio, notes, checks, null);
        }

        if (Suggestion(checks, ratio) is { } suggested)
        {
            return new ScaleResolution(ScaleOutcome.Unresolved, null, notes, checks, string.Create(CultureInfo.InvariantCulture,
                $"The scale note says 1:{ratio}, but {suggested.Agreeing} of {checks.Count} written dimensions agree with 1:{suggested.Ratio} (the sheet may be printed at another size than drawn). Confirm 1:{suggested.Ratio} or calibrate the page."))
            {
                SuggestedRatio = suggested.Ratio,
                SuggestedAgreeing = suggested.Agreeing,
            };
        }

        var issue = checks.Count == 0
            ? string.Create(CultureInfo.InvariantCulture, $"The scale note 1:{ratio} could not be checked: no written dimension was found next to a drawn line.")
            : rivalAgreeing > agreeing && agreeing >= MinAgreeingDimensions
                ? string.Create(CultureInfo.InvariantCulture, $"The scale note 1:{ratio} is confirmed by {agreeing} of {checks.Count} written dimensions, but {rivalAgreeing} agree with 1:{rival}.")
                : string.Create(CultureInfo.InvariantCulture, $"The scale note 1:{ratio} is confirmed by {agreeing} of {checks.Count} written dimensions; at least {MinAgreeingDimensions} must agree.");
        return new ScaleResolution(ScaleOutcome.Unresolved, null, notes, checks, issue);
    }

    /// <summary>
    /// Ratios that differ by a power of ten fit the same dimensions read in another unit (500 cm at 1:50 is 500 mm at
    /// 1:5), so they are one group and do not compete with each other.
    /// </summary>
    public static bool SameUnitGroup(int a, int b)
    {
        var (big, small) = a >= b ? (a, b) : (b, a);
        while (big > small && big % 10 == 0)
        {
            big /= 10;
        }

        return big == small;
    }

    /// <summary>The ratio outside the note's unit group that most dimensions fit, and how many fit it.</summary>
    private static (int? Ratio, int Agreeing) StrongestRival(IReadOnlyList<DimensionCheck> checks, int noteRatio)
    {
        var best = ScaleNotes.CommonRatios
            .Where(r => !SameUnitGroup(r, noteRatio))
            .Select(r => (Ratio: r, Agreeing: checks.Count(c => c.FittingRatios.Contains(r))))
            .OrderByDescending(x => x.Agreeing)
            .ThenBy(x => x.Ratio)
            .FirstOrDefault();
        return best.Agreeing == 0 ? (null, 0) : (best.Ratio, best.Agreeing);
    }

    /// <summary>The ratio most dimensions fit, when the evidence is strong; within its unit group the one closest to the note.</summary>
    private static (int Ratio, int Agreeing)? Suggestion(IReadOnlyList<DimensionCheck> checks, int noteRatio)
    {
        var (rival, agreeing) = StrongestRival(checks, noteRatio);
        if (rival is not { } r || agreeing < MinSuggestionAgreeing || agreeing < checks.Count * MinSuggestionShare)
        {
            return null;
        }

        return ScaleNotes.CommonRatios
            .Where(x => SameUnitGroup(x, r))
            .Select(x => (Ratio: x, Agreeing: checks.Count(c => c.FittingRatios.Contains(x))))
            .Where(x => x.Agreeing >= Math.Max(MinSuggestionAgreeing, agreeing / 2))
            .MinBy(x => Math.Abs(Math.Log((double)x.Ratio / noteRatio)));
    }
}

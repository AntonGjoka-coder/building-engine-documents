using System.Globalization;
using System.Text.RegularExpressions;
using BuildingEngine.Scale.Input;

namespace BuildingEngine.Scale.Reading;

/// <summary>
/// Finds scale notes written on a page: "1:100", "M 1 : 50", "Shkalla 1:200", and "1/100" only after a scale word
/// ("SC 1/100", "Scale: 1/50"), so dates and fractions are not taken for scales. Only ratios used on architectural
/// drawings count. Copied from BluepriceAPI's <c>ScaleResolver.FindScaleNotes</c> (main 68e9b8c).
/// </summary>
public static partial class ScaleNotes
{
    /// <summary>Scales used on architectural drawings. Other ratios in text are more likely part numbers or dates.</summary>
    public static readonly IReadOnlySet<int> CommonRatios = new HashSet<int> { 1, 2, 5, 10, 20, 25, 50, 75, 100, 125, 150, 200, 250, 500, 1000 };

    /// <summary>Distinct common ratios written as scale notes on the page, smallest first.</summary>
    public static IReadOnlyList<int> Find(VectorPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var ratios = new SortedSet<int>();
        foreach (var line in TextLines.Of(page.Texts))
        {
            foreach (Match m in ScaleNote().Matches(line.Text))
            {
                if (int.TryParse(m.Groups["ratio"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ratio) && CommonRatios.Contains(ratio))
                {
                    ratios.Add(ratio);
                }
            }
        }

        return ratios.ToList();
    }

    [GeneratedRegex(@"(?:(?:^|[^\d.,:/])1\s?:\s?(?<ratio>\d{1,4})|\b(?:sc|scale|shkalla|shk)\.?\s?:?\s?1\s?/\s?(?<ratio>\d{1,4}))(?![\d.,:/])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ScaleNote();
}

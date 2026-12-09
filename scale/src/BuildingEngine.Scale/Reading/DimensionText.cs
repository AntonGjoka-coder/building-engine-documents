using System.Globalization;
using System.Text.RegularExpressions;

namespace BuildingEngine.Scale.Reading;

/// <summary>
/// Reads a written dimension: "420", "4.20", "4,20", "420cm", "4.20 m", "1200 mm". A bare number may mean metres,
/// centimetres or millimetres, so all three are offered. Copied from BluepriceAPI's <c>ScaleResolver.ParseDimension</c>
/// (main 68e9b8c).
/// </summary>
public static partial class DimensionText
{
    /// <summary>The lengths in metres the text may mean, or null when it is not a dimension.</summary>
    public static IReadOnlyList<double>? Meters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var m = Dimension().Match(text.Trim());
        if (!m.Success)
        {
            return null;
        }

        var number = double.Parse(m.Groups["number"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
        if (number <= 0)
        {
            return null;
        }

        return m.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "m" => [number],
            "cm" => [number / 100],
            "mm" => [number / 1000],
            _ => [number, number / 100, number / 1000],
        };
    }

    [GeneratedRegex(@"^(?<number>\d{1,5}(?:[.,]\d{1,3})?)\s?(?<unit>m|cm|mm)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Dimension();
}

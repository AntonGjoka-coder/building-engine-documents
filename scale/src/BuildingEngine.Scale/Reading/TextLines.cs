// Copied from BluepriceAPI src/Blueprice.Calculation/Drawings/TextLines.cs (main, 68e9b8c); words that touch are
// joined without a space (see Line), and Words joins them into one word with one box.
using BuildingEngine.Scale.Input;

namespace BuildingEngine.Scale.Reading;

public sealed record TextLine(string Text, double X, double Y, double Angle);

/// <summary>Joins words that share a baseline and direction into lines, so phrases like "Shkalla 1 : 100" can be read.</summary>
public static class TextLines
{
    public static IReadOnlyList<TextLine> Of(IReadOnlyList<TextRun> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        return LineWords(words).Select(Line).ToList();
    }

    /// <summary>
    /// The page's words with touching pieces joined into one word and one box (the letters PdfPig gives one by one
    /// on rotated pages), so a number such as "425" can be read and measured whole.
    /// </summary>
    public static IReadOnlyList<TextRun> Words(IReadOnlyList<TextRun> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var joined = new List<TextRun>();
        foreach (var line in LineWords(words))
        {
            var piece = new List<TextRun> { line[0] };
            for (var i = 1; i < line.Count; i++)
            {
                if (!Touch(line[i - 1], line[i]))
                {
                    joined.Add(Merge(piece));
                    piece = [];
                }

                piece.Add(line[i]);
            }

            joined.Add(Merge(piece));
        }

        return joined;
    }

    private static TextRun Merge(List<TextRun> pieces)
    {
        if (pieces.Count == 1)
        {
            return pieces[0];
        }

        var left = pieces.Min(p => p.X);
        var top = pieces.Min(p => p.Y);
        return new TextRun(string.Concat(pieces.Select(p => p.Text)), left, top, pieces.Max(p => p.X + p.Width) - left, pieces.Max(p => p.Y + p.Height) - top, pieces[0].Angle);
    }

    private static List<List<TextRun>> LineWords(IReadOnlyList<TextRun> words)
    {
        var lines = new List<List<TextRun>>();
        // Words share a line when their baselines are within a third of the letter height. Clustering by distance
        // rather than rounding keeps a line together when its words differ slightly in size.
        var groups = new List<List<TextRun>>();
        foreach (var direction in words.Where(w => w.Text.Length > 0).GroupBy(w => w.IsVertical))
        {
            List<TextRun>? current = null;
            var last = double.NegativeInfinity;
            foreach (var word in direction.OrderBy(Baseline))
            {
                if (current is null || Baseline(word) - last > Math.Max(word.Thickness, 1) / 3)
                {
                    current = [];
                    groups.Add(current);
                }

                current.Add(word);
                last = Baseline(word);
            }
        }

        foreach (var group in groups)
        {
            var ordered = group.OrderBy(w => Along(w)).ToList();
            var current = new List<TextRun> { ordered[0] };
            for (var i = 1; i < ordered.Count; i++)
            {
                var previous = current[^1];
                var gap = Along(ordered[i]) - (Along(previous) + previous.Extent);
                if (gap > Math.Max(previous.Thickness, 1) * 1.5)
                {
                    lines.Add(current);
                    current = [];
                }

                current.Add(ordered[i]);
            }

            lines.Add(current);
        }

        return lines;
    }

    /// <summary>
    /// Words closer than a fifth of the letter height are pieces of one word: on rotated pages PdfPig gives every
    /// letter as a word of its own ("D h o m a"). A space between words is wider (about a third of the height). The
    /// taller of the two pieces counts, so a point or comma ("1.20") does not split a number.
    /// </summary>
    public const double JoinGap = 0.2;

    private static TextLine Line(List<TextRun> words)
    {
        var text = new System.Text.StringBuilder(words[0].Text);
        for (var i = 1; i < words.Count; i++)
        {
            text.Append(Touch(words[i - 1], words[i]) ? string.Empty : " ").Append(words[i].Text);
        }

        return new TextLine(text.ToString(), words[0].X, words[0].Y, words[0].Angle);
    }

    private static bool Touch(TextRun previous, TextRun next) =>
        Along(next) - (Along(previous) + previous.Extent) < Math.Max(Math.Max(previous.Thickness, next.Thickness), 1) * JoinGap;

    // Vertical text is ordered and grouped along its own direction.
    private static double Along(TextRun w) => w.IsVertical ? w.Y : w.X;

    private static double Baseline(TextRun w) => w.IsVertical ? w.X : w.Y + w.Height;
}

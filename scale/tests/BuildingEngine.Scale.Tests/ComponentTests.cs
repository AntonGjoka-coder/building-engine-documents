using BuildingEngine.Scale.Input;
using BuildingEngine.Scale.Reading;

namespace BuildingEngine.Scale.Tests;

/// <summary>Pages drawn in points, as BluepriceAPI's DrawingAnalysisTests draw them.</summary>
internal static class Drawing
{
    /// <summary>Paper points for a real length at a scale: 1 m at 1:100 is 10 mm on paper.</summary>
    public static double Points(double meters, int ratio) => meters * 1000 / ratio / DrawingMath.MillimetersPerPoint;

    public static TextRun Word(string text, double x, double y, double angle = 0) => new(text, x, y, text.Length * 5, 8, angle);

    /// <summary>A horizontal dimension: its line, and its number centred just above it.</summary>
    public static (Segment Line, TextRun Text) Dimension(string text, double meters, int ratio, double x, double y)
    {
        var length = Points(meters, ratio);
        var word = Word(text, x + (length / 2) - (text.Length * 2.5), y - 10);
        return (new Segment(x, y, x + length, y, 0.25, false, false), word);
    }

    public static VectorPage Page(IEnumerable<Segment> segments, IEnumerable<TextRun> texts) => new(1, 1190, 842, 0, segments.ToList(), texts.ToList());

    /// <summary>Words written with a space's gap between them.</summary>
    public static List<TextRun> Words(string text, double x = 100, double y = 100)
    {
        var words = new List<TextRun>();
        foreach (var w in text.Split(' '))
        {
            words.Add(Word(w, x, y));
            x += (w.Length * 5) + 3;
        }

        return words;
    }
}

/// <summary>Finding scale notes, on its own.</summary>
public sealed class ScaleNotesTests
{
    [Theory]
    [InlineData("1:100", 100)]
    [InlineData("M 1 : 50", 50)]
    [InlineData("Shkalla 1:200", 200)]
    [InlineData("Date 11:30", null)]
    [InlineData("1:37", null)]
    [InlineData("21:100", null)]
    [InlineData("1:100.5", null)]
    [InlineData("SC 1/100", 100)]
    [InlineData("Scale: 1/50", 50)]
    [InlineData("Date 1/2019", null)]
    [InlineData("1/100", null)]
    public void Reads_scale_notes(string note, int? expected)
    {
        var ratios = ScaleNotes.Find(Drawing.Page([], Drawing.Words(note)));

        Assert.Equal(expected is null ? [] : [expected.Value], ratios);
    }

    [Fact]
    public void Lists_every_scale_on_the_page_once()
    {
        var page = Drawing.Page([], [.. Drawing.Words("1:100", 100, 100), .. Drawing.Words("1:20", 100, 200), .. Drawing.Words("SC 1/100", 100, 300)]);

        Assert.Equal([20, 100], ScaleNotes.Find(page));
    }

    [Fact]
    public void Reads_a_note_whose_letters_a_rotated_page_gives_one_by_one()
    {
        var letters = "1:50".Select((c, i) => new TextRun(c.ToString(), 400, 100 + (i * 5.5), 7, 5, 90)).ToList();

        Assert.Equal([50], ScaleNotes.Find(Drawing.Page([], letters)));
    }
}

/// <summary>Reading a written dimension, on its own.</summary>
public sealed class DimensionTextTests
{
    [Theory]
    [InlineData("420", new[] { 420, 4.2, 0.42 })]
    [InlineData("4,20", new[] { 4.2, 0.042, 0.0042 })]
    [InlineData("4.20 m", new[] { 4.2 })]
    [InlineData("420cm", new[] { 4.2 })]
    [InlineData("1200 mm", new[] { 1.2 })]
    public void Reads_the_lengths_a_number_may_mean(string text, double[] meters)
    {
        Assert.Equal(meters, DimensionText.Meters(text)!.Select(m => Math.Round(m, 6)));
    }

    [Theory]
    [InlineData("Kuzhina")]
    [InlineData("0")]
    [InlineData("4.20.5")]
    [InlineData("12 x 3")]
    public void Ignores_what_is_not_a_dimension(string text)
    {
        Assert.Null(DimensionText.Meters(text));
    }
}

/// <summary>Measuring dimensions against their lines, on its own.</summary>
public sealed class DimensionMatcherTests
{
    [Fact]
    public void Checks_each_number_against_the_line_beside_it()
    {
        var a = Drawing.Dimension("420", 4.2, 100, 100, 300);
        var b = Drawing.Dimension("3,50", 3.5, 50, 100, 500); // drawn at 1:50

        var checks = DimensionMatcher.Check(Drawing.Page([a.Line, b.Line], [a.Text, b.Text]), 100);

        Assert.Equal(2, checks.Count);
        Assert.True(checks.Single(c => c.Text == "420").Agrees);
        Assert.Equal(4.2, checks.Single(c => c.Text == "420").ValueMeters, 6);
        var other = checks.Single(c => c.Text == "3,50");
        Assert.False(other.Agrees);
        Assert.Equal([50], other.FittingRatios);
    }

    [Fact]
    public void Pairs_vertical_numbers_with_vertical_lines_only()
    {
        var length = Drawing.Points(4.2, 100);
        var vertical = new Segment(300, 100, 300, 100 + length, 0.25, false, false);
        var across = new Segment(280, 100 + (length / 2), 320, 100 + (length / 2), 0.25, false, false);
        var text = new TextRun("420", 290, 100 + (length / 2) - 7, 8, 15, 90);

        Assert.Equal(vertical, DimensionMatcher.NearestParallelSegment([across, vertical], text));
    }

    [Fact]
    public void Leaves_a_number_with_no_line_beside_it_out()
    {
        var far = new Segment(100, 600, 400, 600, 0.25, false, false);

        Assert.Empty(DimensionMatcher.Check(Drawing.Page([far], [Drawing.Word("420", 200, 300)]), 100));
    }

    [Fact]
    public void Reads_a_number_whose_digits_a_rotated_page_gives_one_by_one()
    {
        // "420" running down a vertical dimension line, one word per digit.
        var length = Drawing.Points(4.2, 100);
        var line = new Segment(300, 100, 300, 100 + length, 0.25, false, false);
        var digits = "420".Select((c, i) => new TextRun(c.ToString(), 290, 100 + (length / 2) - 8 + (i * 5.2), 7, 5, 90)).ToList();

        var check = Assert.Single(DimensionMatcher.Check(Drawing.Page([line], digits), 100));

        Assert.Equal("420", check.Text);
        Assert.True(check.Agrees);
    }
}

/// <summary>The decision, on its own and over whole pages (BluepriceAPI's DrawingAnalysisTests).</summary>
public sealed class ScaleDeciderTests
{
    [Fact]
    public void Scale_is_established_when_note_and_dimensions_agree()
    {
        var a = Drawing.Dimension("420", 4.2, 100, 100, 300);
        var b = Drawing.Dimension("3,50", 3.5, 100, 100, 500);
        var c = Drawing.Dimension("1200", 1.2, 100, 600, 300); // mm
        var page = Drawing.Page([a.Line, b.Line, c.Line], [a.Text, b.Text, c.Text, Drawing.Word("Shkalla", 900, 800), Drawing.Word("1:100", 940, 800)]);

        var scale = ScaleDecider.Resolve(page);

        Assert.Equal(ScaleOutcome.Established, scale.Outcome);
        Assert.Equal(100, scale.Ratio);
        Assert.Equal(3, scale.Dimensions.Count(d => d.Agrees));
        Assert.Equal(0.0352778, scale.MetersPerPoint!.Value, 6);
        Assert.Null(scale.Issue);
    }

    [Fact]
    public void A_note_alone_is_not_enough()
    {
        var a = Drawing.Dimension("420", 4.2, 50, 100, 300); // drawn at 1:50, labelled 1:100
        var b = Drawing.Dimension("350", 3.5, 100, 100, 500);
        var page = Drawing.Page([a.Line, b.Line], [a.Text, b.Text, .. Drawing.Words("SCALE 1:100", 900, 800)]);

        var scale = ScaleDecider.Resolve(page);

        Assert.Equal(ScaleOutcome.Unresolved, scale.Outcome);
        Assert.Null(scale.MetersPerPoint);
        Assert.Contains("1 of 2", scale.Issue, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_or_several_notes_leave_the_scale_unresolved()
    {
        var a = Drawing.Dimension("420", 4.2, 100, 100, 300);
        var b = Drawing.Dimension("350", 3.5, 100, 100, 500);

        var none = ScaleDecider.Resolve(Drawing.Page([a.Line, b.Line], [a.Text, b.Text]));
        var two = ScaleDecider.Resolve(Drawing.Page([a.Line, b.Line], [a.Text, b.Text, Drawing.Word("1:100", 900, 800), Drawing.Word("1:20", 900, 700)]));

        Assert.Equal(ScaleOutcome.Unresolved, none.Outcome);
        Assert.Contains("No scale note", none.Issue, StringComparison.Ordinal);
        Assert.Equal(ScaleOutcome.Unresolved, two.Outcome);
        Assert.Equal([20, 100], two.NoteRatios);
        Assert.Contains("more than one scale (1:20, 1:100)", two.Issue, StringComparison.Ordinal);
    }

    [Fact]
    public void A_note_with_no_dimension_to_check_it_is_not_trusted()
    {
        var scale = ScaleDecider.Resolve(Drawing.Page([], Drawing.Words("SHKALLA 1:100")));

        Assert.Equal(ScaleOutcome.Unresolved, scale.Outcome);
        Assert.Equal("The scale note 1:100 could not be checked: no written dimension was found next to a drawn line.", scale.Issue);
    }

    [Fact]
    public void Suggests_the_ratio_most_dimensions_agree_with_when_the_note_disagrees()
    {
        // Twelve dimensions drawn at 1:50 on a sheet whose note says 1:100 (a sheet printed at another size).
        var dims = Enumerable.Range(0, 12).Select(i => Drawing.Dimension("420", 4.2, 50, 100, 60 + (i * 60))).ToList();
        var page = Drawing.Page(dims.Select(d => d.Line), dims.Select(d => d.Text).Concat(Drawing.Words("SC 1/100", 900, 800)).Append(Drawing.Word("1:100", 900, 810)));

        var scale = ScaleDecider.Resolve(page);

        Assert.Equal(ScaleOutcome.Unresolved, scale.Outcome);
        Assert.Equal(50, scale.SuggestedRatio);
        Assert.Equal(12, scale.SuggestedAgreeing);
        Assert.Contains("Confirm 1:50", scale.Issue, StringComparison.Ordinal);
    }

    [Fact]
    public void Does_not_trust_a_note_when_more_dimensions_favour_another_scale()
    {
        var checks = new List<DimensionCheck>
        {
            new("420", 100, 4.2, 100, true, [100]),
            new("350", 100, 3.5, 100, true, [100]),
            new("500", 100, 5, 50, false, [50]),
            new("600", 100, 6, 50, false, [50]),
            new("700", 100, 7, 50, false, [50]),
        };

        var scale = ScaleDecider.Decide(100, [100], checks);

        Assert.Equal(ScaleOutcome.Unresolved, scale.Outcome);
        Assert.Equal("The scale note 1:100 is confirmed by 2 of 5 written dimensions, but 3 agree with 1:50.", scale.Issue);
        Assert.Null(scale.SuggestedRatio); // too few to offer
    }

    [Theory]
    [InlineData(50, 5, true)]
    [InlineData(100, 1, true)]
    [InlineData(500, 50, true)]
    [InlineData(50, 100, false)]
    [InlineData(25, 250, true)]
    [InlineData(75, 25, false)]
    public void Ratios_a_power_of_ten_apart_are_one_unit_group(int a, int b, bool same)
    {
        Assert.Equal(same, ScaleDecider.SameUnitGroup(a, b));
    }
}

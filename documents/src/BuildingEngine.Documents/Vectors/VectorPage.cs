// Copied from BluepriceAPI src/Blueprice.Calculation/Drawings/VectorPage.cs (main, 68e9b8c).
namespace BuildingEngine.Documents.Vectors;

/// <summary>
/// A straight piece of drawn line in the page frame: PDF points, origin at the top-left of the page as displayed
/// (rotation applied). Curves are flattened into short segments marked <see cref="IsCurve"/>, because door swings
/// and fixtures are recognised by them. <see cref="Layer"/> indexes <see cref="VectorPage.Layers"/>, or is -1 when
/// the PDF has no layers or the line is on none.
/// </summary>
public readonly record struct Segment(double X1, double Y1, double X2, double Y2, double Width, bool IsCurve, bool IsFilled, int Layer = -1)
{
    public double Length => Math.Sqrt(((X2 - X1) * (X2 - X1)) + ((Y2 - Y1) * (Y2 - Y1)));

    /// <summary>Direction in degrees, folded into [0, 180).</summary>
    public double Angle => DrawingMath.FoldAngle(Math.Atan2(Y2 - Y1, X2 - X1) * 180 / Math.PI);
}

/// <summary>A word on the page with its box in the page frame. <see cref="Angle"/> is the reading direction in degrees.</summary>
public sealed record TextRun(string Text, double X, double Y, double Width, double Height, double Angle)
{
    public double CenterX => X + (Width / 2);

    public double CenterY => Y + (Height / 2);

    /// <summary>Text running up or down the page, such as vertical dimensions.</summary>
    public bool IsVertical => DrawingMath.AngleDifference(Angle, 90) < 45;

    /// <summary>Size along the reading direction.</summary>
    public double Extent => IsVertical ? Height : Width;

    /// <summary>Size across the reading direction (the letter height).</summary>
    public double Thickness => IsVertical ? Width : Height;
}

/// <summary>Everything read from one PDF page. Extracted once per uploaded document and served to every analysis step.</summary>
public sealed record VectorPage(int Number, double Width, double Height, int Rotation, IReadOnlyList<Segment> Segments, IReadOnlyList<TextRun> Texts)
{
    /// <summary>Pages with fewer drawn segments are treated as scans or text pages, not vector drawings.</summary>
    public const int MinSegmentsForVectorDrawing = 50;

    public bool HasVectorContent => Segments.Count >= MinSegmentsForVectorDrawing;

    /// <summary>Names of the PDF's layers (optional content groups, e.g. CAD layers "A-WALL", "Furniture").</summary>
    public IReadOnlyList<string> Layers { get; init; } = [];

    /// <summary>The layer name of a segment, or null.</summary>
    public string? LayerOf(Segment segment) => segment.Layer >= 0 && segment.Layer < Layers.Count ? Layers[segment.Layer] : null;
}

public static class DrawingMath
{
    /// <summary>Millimetres per PDF point (1/72 inch).</summary>
    public const double MillimetersPerPoint = 25.4 / 72;

    public static double FoldAngle(double degrees)
    {
        var a = degrees % 180;
        return a < 0 ? a + 180 : a;
    }

    /// <summary>Smallest difference between two folded directions, in degrees (0 to 90).</summary>
    public static double AngleDifference(double a, double b)
    {
        var d = Math.Abs(FoldAngle(a) - FoldAngle(b));
        return Math.Min(d, 180 - d);
    }

    /// <summary>
    /// Maps a point from PDF user space (origin bottom-left of the media box) to the page frame: origin top-left of
    /// the page as displayed, after the page's /Rotate (clockwise, a multiple of 90).
    /// </summary>
    public static (double X, double Y) ToPageFrame(double x, double y, double boxLeft, double boxBottom, double boxWidth, double boxHeight, int rotation)
    {
        var u = x - boxLeft;
        var v = boxHeight - (y - boxBottom);
        return (((rotation % 360) + 360) % 360) switch
        {
            90 => (boxHeight - v, u),
            180 => (boxWidth - u, boxHeight - v),
            270 => (v, boxWidth - u),
            _ => (u, v),
        };
    }
}

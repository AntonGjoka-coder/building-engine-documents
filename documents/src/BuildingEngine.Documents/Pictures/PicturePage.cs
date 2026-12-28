using BuildingEngine.Documents.Vectors;

namespace BuildingEngine.Documents.Pictures;

/// <summary>
/// Draws the walls and openings traced in a picture as the page an architect's program would export, on layers and at
/// 1:<see cref="Ratio"/>, so that every step after this one reads it like any other plan.
/// </summary>
public static class PicturePage
{
    /// <summary>The scale of the page made from a picture.</summary>
    public const int Ratio = 100;

    private const double Margin = 60;

    private static readonly string[] LayerNames = ["A-WALL", "A-DOOR", "A-WINDOW"];

    /// <param name="areaSquareMeters">The plan's total area, walls and balconies included.</param>
    /// <param name="widthMeters">The plan's overall width; it wins over the area.</param>
    public static VectorPage Read(Stream file, double? areaSquareMeters, double? widthMeters)
    {
        if (areaSquareMeters is null && widthMeters is null)
        {
            throw new PictureRejectedException("A picture has no scale: give the plan's total area or its overall width.");
        }

        if (areaSquareMeters is < 10 or > 5000 || widthMeters is < 2 or > 200)
        {
            throw new PictureRejectedException("The area has to be from 10 to 5000 m2 and the width from 2 to 200 m.");
        }

        var tracing = WallTracer.Trace(Picture.Read(file), areaSquareMeters, widthMeters);
        var metersPerPixel = widthMeters is { } w ? w / (tracing.Right - tracing.Left) : Math.Sqrt(areaSquareMeters!.Value / tracing.OutlineArea);
        return Draw(tracing, metersPerPixel);
    }

    internal static VectorPage Draw(Tracing tracing, double metersPerPixel)
    {
        var points = metersPerPixel * 1000 / DrawingMath.MillimetersPerPoint / Ratio;
        var segments = new List<Segment>();
        foreach (var wall in tracing.Walls)
        {
            (double X, double Y) At(double along, double across) => wall.Horizontal
                ? (Margin + ((along - tracing.Left) * points), Margin + ((across - tracing.Top) * points))
                : (Margin + ((across - tracing.Left) * points), Margin + ((along - tracing.Top) * points));
            void Line(double a0, double c0, double a1, double c1, int layer, bool curve = false)
            {
                var ((x0, y0), (x1, y1)) = (At(a0, c0), At(a1, c1));
                segments.Add(new Segment(x0, y0, x1, y1, layer == 0 ? 0.5 : 0.25, curve, false, layer));
            }

            void Faces(double from, double to)
            {
                if (to - from > 0.5)
                {
                    Line(from, wall.Low, to, wall.Low, 0);
                    Line(from, wall.High, to, wall.High, 0);
                }
            }

            var cursor = wall.From;
            var middle = (wall.Low + wall.High) / 2;
            foreach (var o in wall.Openings)
            {
                Faces(cursor, o.From);
                // No jambs: next to a wall that crosses here they would stand beside its faces as a third line, like hatching.
                cursor = o.To;
                if (o.Kind is TracedKind.Window or TracedKind.Balcony)
                {
                    var apart = wall.Thickness * 0.15;
                    Line(o.From, middle - apart, o.To, middle - apart, 2);
                    Line(o.From, middle + apart, o.To, middle + apart, 2);
                }
                else if (o.Kind == TracedKind.Door)
                {
                    // Which way it opens is not read: it is drawn with its hinge at the first jamb, an outer one into the plan.
                    var wide = o.To - o.From;
                    var (face, way) = o.IntoLow ? (wall.Low, -1) : (wall.High, 1);
                    Line(o.From, face, o.From, face + (way * wide), 1);
                    const int Steps = 12;
                    for (var i = 0; i < Steps; i++)
                    {
                        var (a, b) = (Math.PI / 2 * i / Steps, Math.PI / 2 * (i + 1) / Steps);
                        Line(o.From + (wide * Math.Cos(a)), face + (way * wide * Math.Sin(a)), o.From + (wide * Math.Cos(b)), face + (way * wide * Math.Sin(b)), 1, curve: true);
                    }
                }
            }

            Faces(cursor, wall.To);
        }

        // Named as an architect would, so that the room is known for what it is.
        const double Wide = 24, High = 6;
        var names = tracing.Balconies.Select(b => new TextRun("Ballkon", Margin + ((b.X - tracing.Left) * points) - (Wide / 2), Margin + ((b.Y - tracing.Top) * points) - (High / 2), Wide, High, 0)).ToList();
        return new VectorPage(1, ((tracing.Right - tracing.Left) * points) + (2 * Margin), ((tracing.Bottom - tracing.Top) * points) + (2 * Margin), 0, segments, names) { Layers = LayerNames };
    }
}

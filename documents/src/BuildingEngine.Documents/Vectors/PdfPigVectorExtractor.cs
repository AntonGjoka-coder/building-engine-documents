using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Tokens;

// Copied from BluepriceAPI src/Blueprice.Infrastructure/Storage/PdfPigVectorExtractor.cs (main, 68e9b8c).
namespace BuildingEngine.Documents.Vectors;

/// <summary>
/// Reads drawn paths and words with PdfPig (Apache 2.0) and moves them to the page frame (origin top-left as
/// displayed, y down). Curves are flattened to short segments.
/// </summary>
internal static class PdfPigVectorExtractor
{
    /// <summary>Pages with more segments are cut off here, so one pathological page cannot exhaust memory.</summary>
    public const int MaxSegmentsPerPage = 400_000;

    private const int CurveSteps = 8;

    public static IReadOnlyList<VectorPage> Extract(Stream pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.GetPages().Select(ReadPage).ToList();
    }

    private static VectorPage ReadPage(Page page)
    {
        var box = page.MediaBox.Bounds;
        var rotation = page.Rotation.Value;
        var (width, height) = rotation is 90 or 270 ? (box.Height, box.Width) : (box.Width, box.Height);

        // PdfPig already turns paths and words by the page's /Rotate: on a rotated page they arrive in the displayed
        // page's frame (y up), and only the flip to y down is left. Blueprice's copy turned them a second time, which
        // put rotated pages' lines outside the page; ReadingTests and the end-to-end test cover this.
        (double X, double Y) Map(PdfPoint p) => rotation == 0
            ? DrawingMath.ToPageFrame(p.X, p.Y, box.Left, box.Bottom, box.Width, box.Height, 0)
            : (p.X, height - p.Y);

        var (layers, layerOf) = ReadLayers(page);
        var segments = new List<Segment>();
        foreach (var path in page.Paths)
        {
            var layer = layerOf.TryGetValue(path, out var index) ? index : -1;
            if (path.IsClipping || !(path.IsStroked || path.IsFilled))
            {
                continue;
            }

            var lineWidth = path.IsStroked ? (double)path.LineWidth : 0;
            var filled = path.IsFilled && !path.IsStroked;
            foreach (var subpath in path)
            {
                PdfPoint? start = null;
                PdfPoint? current = null;
                foreach (var command in subpath.Commands)
                {
                    if (segments.Count >= MaxSegmentsPerPage)
                    {
                        break;
                    }

                    switch (command)
                    {
                        case PdfSubpath.Move move:
                            start = current = move.Location;
                            break;
                        case PdfSubpath.Line line:
                            Add(line.From, line.To, false);
                            current = line.To;
                            break;
                        case PdfSubpath.BezierCurve curve:
                            foreach (var piece in curve.ToLines(CurveSteps))
                            {
                                Add(piece.From, piece.To, true);
                            }

                            current = curve.EndPoint;
                            break;
                        case PdfSubpath.Close when start is { } s && current is { } c:
                            Add(c, s, false);
                            current = s;
                            break;
                    }
                }
            }

            void Add(PdfPoint from, PdfPoint to, bool isCurve)
            {
                var a = Map(from);
                var b = Map(to);
                if (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) > 0.01)
                {
                    segments.Add(new Segment(a.X, a.Y, b.X, b.Y, lineWidth, isCurve, filled, layer));
                }
            }
        }

        var texts = new List<TextRun>();
        foreach (var word in page.GetWords())
        {
            var text = word.Text.Trim();
            if (text.Length == 0)
            {
                continue;
            }

            var r = word.BoundingBox;
            var corners = new[] { r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight }.Select(Map).ToList();
            var left = corners.Min(c => c.X);
            var top = corners.Min(c => c.Y);

            // PDF angles turn counter-clockwise with y up; the page frame has y down. PdfPig's angle already includes
            // the page rotation.
            var angle = DrawingMath.FoldAngle(-r.Rotation);
            texts.Add(new TextRun(text, left, top, corners.Max(c => c.X) - left, corners.Max(c => c.Y) - top, angle));
        }

        return new VectorPage(page.Number, width, height, rotation, segments, texts) { Layers = layers };
    }

    /// <summary>
    /// The page's layers (optional content groups, as CAD programs export them) and the layer of each path. The
    /// innermost layer wins when layers are nested. Pages without layers return empty lists.
    /// </summary>
    private static (List<string> Layers, Dictionary<PdfPath, int> LayerOf) ReadLayers(Page page)
    {
        var layers = new List<string>();
        var layerOf = new Dictionary<PdfPath, int>(ReferenceEqualityComparer.Instance);
        IReadOnlyList<MarkedContentElement> marked;
        try
        {
            marked = page.GetMarkedContents();
        }
        catch (InvalidOperationException)
        {
            return (layers, layerOf);
        }

        void Walk(MarkedContentElement element, int current)
        {
            if (element.Tag == "OC" && element.Properties is { } properties && properties.TryGet(NameToken.Name, out var token))
            {
                var name = token switch
                {
                    StringToken s => s.Data,
                    HexToken h => h.Data,
                    _ => token.ToString() ?? string.Empty,
                };
                current = layers.IndexOf(name);
                if (current < 0)
                {
                    layers.Add(name);
                    current = layers.Count - 1;
                }
            }

            if (current >= 0)
            {
                foreach (var path in element.Paths)
                {
                    layerOf[path] = current;
                }
            }

            foreach (var child in element.Children)
            {
                Walk(child, current);
            }
        }

        foreach (var element in marked)
        {
            Walk(element, -1);
        }

        return (layers, layerOf);
    }
}

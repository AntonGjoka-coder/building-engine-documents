namespace BuildingEngine.Documents.Pictures;

public enum TracedKind
{
    Door,
    Window,
    Passage,

    /// <summary>The open side of a balcony, between two walls that end together.</summary>
    Balcony,
}

/// <summary>An opening in a traced wall: from and to along the wall, in pixels.</summary>
/// <param name="IntoLow">A door that opens to the side of the wall's low face, as the entrance of a flat below its corridor.</param>
public sealed record TracedOpening(double From, double To, TracedKind Kind, bool IntoLow = false);

/// <summary>
/// A straight wall in the picture, in pixels: it runs along x (<see cref="Horizontal"/>) or y from <see cref="From"/>
/// to <see cref="To"/>, with its faces at <see cref="Low"/> and <see cref="High"/> across.
/// </summary>
public sealed record TracedWall(bool Horizontal, double Low, double High, double From, double To, IReadOnlyList<TracedOpening> Openings)
{
    public double Thickness => High - Low;
}

/// <param name="OutlineArea">What the walls enclose, themselves and balconies included, in square pixels.</param>
public sealed record Tracing(IReadOnlyList<TracedWall> Walls, double Left, double Top, double Right, double Bottom, double OutlineArea)
{
    /// <summary>The middle of each balcony, in pixels.</summary>
    public IReadOnlyList<(double X, double Y)> Balconies { get; init; } = [];
}

/// <summary>
/// Finds the walls of a plan in a picture of it, seen straight from above with the walls cut and filled in one dark
/// or grey colour, as sales renderings and filled plans show them. The wall colour is the most common even dark
/// colour; what is that colour and long and narrow, upright or level, is wall. A gap between two pieces in line is
/// an opening: outside it is a window (the entrance is told by its dark leaf), inside a door, or a passage when wide.
/// A small space open to the outside over its whole width is a balcony.
/// These are proposals: the architect checks them. Slanted and curved walls, and walls drawn only as lines, are not found.
/// </summary>
public static class WallTracer
{
    private const double MinThickness = 0.07, MaxThickness = 0.6, MinLength = 0.3;
    private const double MinOpening = 0.5, MaxInside = 1.6, MaxOutside = 3, WidestDoor = 1.0, MaxBalcony = 4;

    /// <summary>At its edge the walls' colour runs into the next one: half a pixel of that is wall.</summary>
    private const double Edge = 0.5;

    private sealed class Piece
    {
        public required bool Horizontal { get; init; }
        public required double Low { get; set; }
        public required double High { get; set; }
        public required double From { get; set; }
        public required double To { get; set; }
        public List<(double From, double To)> Gaps { get; } = [];
        public double Thickness => High - Low;
        public double Length => To - From;
    }

    /// <param name="areaSquareMeters">The total area written with the plan, if known.</param>
    /// <param name="widthMeters">The plan's overall width, if known; it wins over the area.</param>
    public static Tracing Trace(Picture picture, double? areaSquareMeters, double? widthMeters)
    {
        ArgumentNullException.ThrowIfNull(picture);
        Tracing? best = null;
        foreach (var color in WallColors(picture))
        {
            var mask = Mask(picture, color);
            if (Bounds(mask) is not { } b)
            {
                continue;
            }

            // A first scale from the box the walls stand in, good enough for what is too thin or too wide.
            var scale = widthMeters is { } w ? w / (b.Right - b.Left) : Math.Sqrt((areaSquareMeters ?? 100) / ((b.Right - b.Left) * (b.Bottom - b.Top) * 0.95));
            var found = Read(picture, mask, color, scale);
            if (found is not null && (best is null || found.OutlineArea > best.OutlineArea * 1.1))
            {
                best = found;
            }
        }

        return best ?? throw new PictureRejectedException(
            "No walls were found in the picture. It has to show the plan straight from above, with the walls filled in one dark or grey colour.");
    }

    // ---- The colour of the walls ----

    private readonly record struct Color(double R, double G, double B)
    {
        public double Light => (R + G + B) / 3;
    }

    /// <summary>The most common even, greyish and not light colours, most common first.</summary>
    private static List<Color> WallColors(Picture p)
    {
        var count = new long[32];
        var sums = new double[32, 3];
        for (var y = 0; y < p.Height - 2; y++)
        {
            for (var x = 0; x < p.Width - 2; x++)
            {
                var i = ((y * p.Width) + x) * 3;
                int r = p.Rgb[i], g = p.Rgb[i + 1], b = p.Rgb[i + 2];
                if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 40 || r + g + b > 510 || !Same(i, i + 6) || !Same(i, i + (p.Width * 6)))
                {
                    continue;
                }

                var bin = (r + g + b) / 24;
                count[bin]++;
                sums[bin, 0] += r;
                sums[bin, 1] += g;
                sums[bin, 2] += b;
            }
        }

        bool Same(int i, int j) => Math.Abs(p.Rgb[i] - p.Rgb[j]) + Math.Abs(p.Rgb[i + 1] - p.Rgb[j + 1]) + Math.Abs(p.Rgb[i + 2] - p.Rgb[j + 2]) <= 18;

        var least = p.Width * p.Height * 0.004;
        long Near(int i) => count[i] + (i > 0 ? count[i - 1] : 0) + (i < 31 ? count[i + 1] : 0);
        return [.. Enumerable.Range(0, 32)
            .Where(i => count[i] > 0 && Near(i) >= least && (i == 0 || count[i] >= count[i - 1]) && (i == 31 || count[i] > count[i + 1]))
            .OrderByDescending(Near).Take(3)
            .Select(i => new Color(sums[i, 0] / count[i], sums[i, 1] / count[i], sums[i, 2] / count[i]))];
    }

    private static bool[,] Mask(Picture p, Color c)
    {
        var mask = new bool[p.Width, p.Height];
        for (var y = 0; y < p.Height; y++)
        {
            for (var x = 0; x < p.Width; x++)
            {
                var i = ((y * p.Width) + x) * 3;
                double r = p.Rgb[i] - c.R, g = p.Rgb[i + 1] - c.G, b = p.Rgb[i + 2] - c.B;
                // Near the colour, or as dark as it and darker when the walls are black.
                mask[x, y] = Math.Max(Math.Abs(r), Math.Max(Math.Abs(g), Math.Abs(b))) <= 16 || (c.Light < 45 && p.Rgb[i] + p.Rgb[i + 1] + p.Rgb[i + 2] < 210);
            }
        }

        return mask;
    }

    private static (int Left, int Top, int Right, int Bottom)? Bounds(bool[,] mask)
    {
        int width = mask.GetLength(0), height = mask.GetLength(1);
        // Lines that hold a fair length of wall: writing beside the plan does not.
        var columns = Enumerable.Range(0, width).Where(x => Longest(height, y => mask[x, y]) > height * 0.05).ToList();
        var rows = Enumerable.Range(0, height).Where(y => Longest(width, x => mask[x, y]) > width * 0.05).ToList();
        return columns.Count < 2 || rows.Count < 2 ? null : (columns[0], rows[0], columns[^1] + 1, rows[^1] + 1);
    }

    private static int Longest(int n, Func<int, bool> on)
    {
        int best = 0, run = 0;
        for (var i = 0; i < n; i++)
        {
            run = on(i) ? run + 1 : 0;
            best = Math.Max(best, run);
        }

        return best;
    }

    // ---- The walls ----

    private static Tracing? Read(Picture picture, bool[,] mask, Color color, double scale)
    {
        var pieces = Join([.. Pieces(mask, scale).Where(p => Even(picture, p, p.From, p.To, color))], mask, scale, (p, from, to) => Even(picture, p, from, to, color));
        pieces = Network(WithoutSpurs(Network(pieces), scale));
        if (pieces.Count < 4)
        {
            return null;
        }

        double left = pieces.Min(p => p.Horizontal ? p.From : p.Low), right = pieces.Max(p => p.Horizontal ? p.To : p.High);
        double top = pieces.Min(p => p.Horizontal ? p.Low : p.From), bottom = pieces.Max(p => p.Horizontal ? p.High : p.To);
        var size = (Width: picture.Width, Height: picture.Height);
        var outside = Outside(pieces, size);
        var balconies = Balconies(pieces, outside, size, scale);
        pieces.AddRange(balconies);
        var before = outside;
        outside = Outside(pieces, size);
        var area = 0;
        foreach (var o in outside)
        {
            area += o ? 0 : 1;
        }

        // Walls that enclose next to nothing are no plan.
        if (area < (right - left) * (bottom - top) * 0.4)
        {
            return null;
        }

        var kinds = Kinds(picture, pieces, balconies, before, outside, color, scale);
        var open = OpenSpaces(pieces, kinds, outside, scale);
        return new Tracing(
            [.. pieces.Select(p => new TracedWall(p.Horizontal, p.Low - Edge, p.High + Edge, p.From - Edge, p.To + Edge,
                [.. p.Gaps.OrderBy(g => g.From).Select(g => new TracedOpening(g.From + Edge, g.To - Edge, kinds[(p, g.From)], At(outside, p, (g.From + g.To) / 2, p.High + 4)))]))],
            left - Edge, top - Edge, right + Edge, bottom + Edge, area) { Balconies = open };
    }

    /// <summary>The parts of the mask that are longer one way than the other, cut where their faces step.</summary>
    private static List<Piece> Pieces(bool[,] mask, double scale)
    {
        int width = mask.GetLength(0), height = mask.GetLength(1);
        var level = Runs(width, height, (x, y) => mask[x, y]);
        var upright = Runs(height, width, (y, x) => mask[x, y]);
        double thinnest = MinThickness / scale, thickest = MaxThickness / scale;
        var pieces = new List<Piece>();
        foreach (var horizontal in new[] { true, false })
        {
            int along = horizontal ? width : height, across = horizontal ? height : width;
            bool On(int a, int c)
            {
                var (own, other) = horizontal ? (level[a, c], upright[c, a]) : (upright[a, c], level[c, a]);
                return own > 0 && (horizontal ? own >= other : own > other) && other <= thickest;
            }

            var open = new List<(int Low, int High, List<(int Low, int High)> Faces, int From, int Last)>();
            void Close(int at)
            {
                foreach (var o in open.Where(o => o.Last < at - 1).ToList())
                {
                    open.Remove(o);
                    pieces.Add(new Piece
                    {
                        Horizontal = horizontal, Low = Median(o.Faces.Select(f => f.Low)), High = Median(o.Faces.Select(f => f.High)), From = o.From, To = o.Last + 1,
                    });
                }
            }

            for (var a = 0; a < along; a++)
            {
                for (var c = 0; c < across; c++)
                {
                    if (!On(a, c))
                    {
                        continue;
                    }

                    var low = c;
                    while (c < across && On(a, c))
                    {
                        c++;
                    }

                    if (c - low < thinnest)
                    {
                        continue;
                    }

                    var i = open.FindIndex(o => o.Last >= a - 2 && o.Last < a && Math.Abs(o.Low - low) <= 2 && Math.Abs(o.High - c) <= 2);
                    if (i < 0)
                    {
                        open.Add((low, c, [(low, c)], a, a));
                    }
                    else
                    {
                        open[i].Faces.Add((low, c));
                        open[i] = open[i] with { Last = a };
                    }
                }

                Close(a);
            }

            Close(int.MaxValue);
        }

        return [.. pieces.Where(p => p.Length >= 3)];
    }

    /// <summary>True for one flat colour, the walls': cloth and stone of that colour have folds and grain.</summary>
    private static bool Even(Picture picture, Piece p, double from, double to, Color color)
    {
        double sum = 0, squares = 0;
        var n = 0;
        // Without the edges, where the colour runs into the next one.
        double inset = p.Thickness > 8 ? 2 : p.Thickness > 4 ? 1 : 0, ends = to - from > 8 ? 2 : 0;
        for (var a = (int)(from + ends); a < to - ends; a++)
        {
            for (var c = (int)(p.Low + inset); c < p.High - inset; c++)
            {
                var i = (((p.Horizontal ? c : a) * picture.Width) + (p.Horizontal ? a : c)) * 3;
                var light = (picture.Rgb[i] + picture.Rgb[i + 1] + picture.Rgb[i + 2]) / 3d;
                sum += light;
                squares += light * light;
                n++;
            }
        }

        var mean = sum / Math.Max(1, n);
        return n > 0 && Math.Abs(mean - color.Light) <= 10 && Math.Sqrt(Math.Max(0, (squares / n) - (mean * mean))) <= 5;
    }

    /// <summary>For each pixel that is on, how long the run along the first axis is that it stands in; breaks of two pixels are bridged.</summary>
    private static int[,] Runs(int along, int across, Func<int, int, bool> on)
    {
        var runs = new int[along, across];
        for (var c = 0; c < across; c++)
        {
            for (var a = 0; a < along; a++)
            {
                if (!on(a, c))
                {
                    continue;
                }

                var end = a;
                for (var next = a; next < along && next - end <= 2; next++)
                {
                    if (on(next, c))
                    {
                        end = next;
                    }
                }

                for (var i = a; i <= end; i++)
                {
                    runs[i, c] = end - a + 1;
                }

                a = end;
            }
        }

        return runs;
    }

    private static double Median(IEnumerable<int> values)
    {
        var sorted = values.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    /// <summary>Carries pieces on through corners and crossings, and joins those in line, with the openings between them.</summary>
    private static List<Piece> Join(List<Piece> all, bool[,] mask, double scale, Func<Piece, double, double, bool> even)
    {
        var walls = new List<Piece>();
        foreach (var piece in all.OrderByDescending(p => p.Length))
        {
            if (Covered(piece, piece.From, piece.To, walls))
            {
                continue;
            }

            // Most of a short wall can be corners, which its neighbours have: only what it is with them is measured.
            var seed = (piece.From + piece.To) / 2;
            Carry(piece, mask, scale, walls);
            Trim(piece, seed, (from, to) => even(piece, from, to));
            var solid = Solids(piece).First(r => seed >= r.From - 1 && seed <= r.To + 1);
            if ((solid.To - solid.From) * scale < MinLength || solid.To - solid.From < piece.Thickness * 1.3 || !StandsOut(piece, solid.From, solid.To, walls, even))
            {
                continue;
            }

            var inLine = walls.FirstOrDefault(w => w.Horizontal == piece.Horizontal && SameFaces(w, piece) && piece.From <= w.To + 1 && piece.To >= w.From - 1);
            if (inLine is null)
            {
                walls.Add(piece);
                continue;
            }

            inLine.Gaps.AddRange(piece.Gaps.Where(g => !inLine.Gaps.Any(h => g.From < h.To && h.From < g.To)));
            (inLine.From, inLine.To) = (Math.Min(inLine.From, piece.From), Math.Max(inLine.To, piece.To));
        }

        return walls;
    }

    /// <summary>The stretches of wall between a piece's openings.</summary>
    private static List<(double From, double To)> Solids(Piece p)
    {
        var gaps = p.Gaps.OrderBy(g => g.From).ToList();
        return [.. gaps.Select(g => g.To).Prepend(p.From).Zip(gaps.Select(g => g.From).Append(p.To), (from, to) => (from, to))];
    }

    /// <summary>Takes back what a piece was carried to past an opening when that is not of the walls' even colour.</summary>
    private static void Trim(Piece p, double seed, Func<double, double, bool> even)
    {
        while (Solids(p) is { Count: > 1 } s && seed < s[^1].From && !even(s[^1].From, s[^1].To))
        {
            p.To = s[^2].To;
            p.Gaps.RemoveAll(g => g.From >= p.To - 0.5);
        }

        while (Solids(p) is { Count: > 1 } s && seed > s[0].To && !even(s[0].From, s[0].To))
        {
            p.From = s[1].From;
            p.Gaps.RemoveAll(g => g.To <= p.From + 0.5);
        }
    }

    /// <summary>True when a stretch is a wall of its own beside the walls it crosses, not a smudge on the side of one.</summary>
    private static bool StandsOut(Piece p, double from, double to, List<Piece> walls, Func<Piece, double, double, bool> even)
    {
        var cuts = walls.Where(w => w.Horizontal != p.Horizontal && w.From < p.High && w.To > p.Low && w.High > from && w.Low < to).OrderBy(w => w.Low).ToList();
        double at = from, longest = 0;
        foreach (var (low, high) in cuts.Select(w => (w.Low, w.High)).Append((to, to)))
        {
            if (low - at > longest)
            {
                longest = even(p, at, low) ? low - at : longest;
            }

            at = Math.Max(at, high);
        }

        return longest >= p.Thickness * 0.5;
    }

    private static bool SameFaces(Piece a, Piece b) => Math.Abs(a.Low - b.Low) <= 2.5 && Math.Abs(a.High - b.High) <= 2.5;

    /// <summary>True when most of a stretch of a piece lies in a wall found before that runs the same way.</summary>
    private static bool Covered(Piece p, double from, double to, List<Piece> walls) => walls.Any(w => w.Horizontal == p.Horizontal
        && Math.Min(w.High, p.High) - Math.Max(w.Low, p.Low) > Math.Min(w.Thickness, p.Thickness) * 0.5
        && Math.Min(w.To, to) - Math.Max(w.From, from) > (to - from) * 0.7
        && !w.Gaps.Any(g => from >= g.From && to <= g.To));

    private static void Carry(Piece p, bool[,] mask, double scale, List<Piece> walls)
    {
        const int Deep = 4;
        int limit = mask.GetLength(p.Horizontal ? 0 : 1), sides = mask.GetLength(p.Horizontal ? 1 : 0);
        int low = (int)p.Low + 1, high = Math.Max((int)p.High - 1, (int)p.Low + 2);
        bool On(int a, int c) => a >= 0 && a < limit && c >= 0 && c < sides && (p.Horizontal ? mask[a, c] : mask[c, a]);
        bool Solid(int a)
        {
            var on = 0;
            for (var c = low; c < high; c++)
            {
                on += On(a, c) ? 1 : 0;
            }

            return on >= (high - low) * 0.8;
        }

        // How far the wall reaches to one side just behind a jamb, or null where another wall goes on from there.
        double? Reach(int at, int way, int side)
        {
            var middle = (low + high) / 2;
            var most = (p.Thickness / 2) + 4;
            var reach = Enumerable.Range(1, 3).Select(i =>
            {
                var far = 0;
                while (far <= most && (On(at + (i * way), middle + (far * side)) || On(at + (i * way), middle + ((far + 1) * side))))
                {
                    far++;
                }

                return far;
            }).Order().ElementAt(1);
            return reach > most ? null : reach;
        }

        // Both jambs of an opening show the same wall: free on one side at least, with that face in line. Where another wall
        // runs past an end on both sides, the space beyond is a room.
        bool SameWall(int end, int next, int way)
        {
            var faces = new[] { -1, 1 }.Select(side => (Here: Reach(end, -way, side), There: Reach(next, way, side))).ToList();
            var both = faces.Where(f => f.Here is not null && f.There is not null).ToList();
            return both.Count > 0 && both.All(f => Math.Abs(f.Here!.Value - f.There!.Value) <= 2.5);
        }

        // Nothing of the plan lies past an opening in an outer wall.
        bool Outer(int at) => !Enumerable.Range(0, low - 3).Any(c => On(at, c) && On(at, c + 1) && On(at, c + 2)) || !Enumerable.Range(high + 3, Math.Max(0, sides - high - 3)).Any(c => On(at, c) && On(at, c + 1) && On(at, c + 2));

        foreach (var way in new[] { 1, -1 })
        {
            var end = way > 0 ? (int)p.To - 1 : (int)p.From;
            while (true)
            {
                while (Solid(end + way) && !walls.Any(w => !SameFaces(w, p) && Covered(p, end + way, end + way + 1, [w])))
                {
                    end += way;
                }

                var next = end + way;
                while (next >= 0 && next < limit && !Enumerable.Range(0, Deep).All(i => Solid(next + (i * way))))
                {
                    next += way;
                }

                var gap = (Math.Abs(next - end) - 1) * scale;
                if (next < 0 || next >= limit)
                {
                    break;
                }

                // A blemish in the picture is no opening.
                if (gap > 0.12)
                {
                    if (gap < MinOpening || gap > (Outer((end + next) / 2) ? MaxOutside : MaxInside) || !SameWall(end, next, way))
                    {
                        break;
                    }

                    p.Gaps.Add(way > 0 ? (end + 1d, (double)next) : (next + 1d, (double)end));
                }
                else if (Covered(p, next, next + 1, walls))
                {
                    break;
                }

                end = next;
            }

            if (way > 0)
            {
                p.To = end + 1;
            }
            else
            {
                p.From = end;
            }
        }
    }

    /// <summary>
    /// Drops short stubs that lead nowhere: shadows on the side of a wall, and what is drawn past an opening that no
    /// wall closes. A longer free end is a real one, as of a wall that half parts two rooms.
    /// </summary>
    private static List<Piece> WithoutSpurs(List<Piece> all, double scale)
    {
        const double Spur = 0.7;
        var walls = all.ToList();
        bool again;
        do
        {
            again = false;
            foreach (var p in walls.ToList())
            {
                var crossed = walls.Where(w => w.Horizontal != p.Horizontal && w.From < p.High + 2 && w.To > p.Low - 2 && w.High > p.From - 2 && w.Low < p.To + 2).ToList();
                bool Held(double from, double to) => crossed.Any(w => w.High > from - 2 && w.Low < to + 2);
                double Free(double from, double to) => (to - from - crossed.Sum(w => Math.Max(0, Math.Min(w.High, to) - Math.Max(w.Low, from)))) * scale;
                var solids = Solids(p);
                if (solids.Count > 1)
                {
                    // Past its last opening a wall is held by another.
                    if (!Held(solids[^1].From, solids[^1].To) && Free(solids[^1].From, solids[^1].To) < Spur)
                    {
                        p.To = solids[^2].To;
                        p.Gaps.RemoveAll(g => g.From >= p.To - 0.5);
                        again = true;
                    }
                    else if (!Held(solids[0].From, solids[0].To) && Free(solids[0].From, solids[0].To) < Spur)
                    {
                        p.From = solids[1].From;
                        p.Gaps.RemoveAll(g => g.To <= p.From + 0.5);
                        again = true;
                    }
                }
                else if (Free(p.From, p.To) < Spur && !(Held(p.From, p.From) && Held(p.To, p.To) && crossed.Count > 1))
                {
                    walls.Remove(p);
                    again = true;
                }
            }
        }
        while (again);

        return walls;
    }

    /// <summary>The largest set of walls that touch each other: the plan, without what is drawn in its rooms or beside it.</summary>
    private static List<Piece> Network(List<Piece> walls)
    {
        var left = walls.ToList();
        List<Piece> best = [];
        while (left.Count > 0)
        {
            List<Piece> net = [left[0]];
            left.RemoveAt(0);
            for (var i = 0; i < net.Count; i++)
            {
                var touching = left.Where(o => Touch(net[i], o)).ToList();
                net.AddRange(touching);
                left.RemoveAll(touching.Contains);
            }

            if (net.Sum(p => p.Length) > best.Sum(p => p.Length))
            {
                best = net;
            }
        }

        return best;
    }

    private static (double X0, double Y0, double X1, double Y1) Box(Piece p) => p.Horizontal ? (p.From, p.Low, p.To, p.High) : (p.Low, p.From, p.High, p.To);

    private static bool Touch(Piece a, Piece b)
    {
        var (p, q) = (Box(a), Box(b));
        return p.X0 <= q.X1 + 2 && q.X0 <= p.X1 + 2 && p.Y0 <= q.Y1 + 2 && q.Y0 <= p.Y1 + 2;
    }

    // ---- Outside and inside ----

    /// <summary>The pixels one reaches from the picture's edge without passing a wall or an opening in one.</summary>
    private static bool[,] Outside(List<Piece> walls, (int Width, int Height) size)
    {
        var closed = Closed(walls, size);
        var outside = new bool[size.Width, size.Height];
        var next = new Stack<(int X, int Y)>();
        void Visit(int x, int y)
        {
            if (x >= 0 && y >= 0 && x < size.Width && y < size.Height && !outside[x, y] && !closed[x, y])
            {
                outside[x, y] = true;
                next.Push((x, y));
            }
        }

        for (var x = 0; x < size.Width; x++)
        {
            Visit(x, 0);
            Visit(x, size.Height - 1);
        }

        for (var y = 0; y < size.Height; y++)
        {
            Visit(0, y);
            Visit(size.Width - 1, y);
        }

        while (next.TryPop(out var at))
        {
            Visit(at.X + 1, at.Y);
            Visit(at.X - 1, at.Y);
            Visit(at.X, at.Y + 1);
            Visit(at.X, at.Y - 1);
        }

        return outside;
    }

    /// <summary>The pixels of the walls and of the openings in them.</summary>
    private static bool[,] Closed(List<Piece> walls, (int Width, int Height) size)
    {
        var closed = new bool[size.Width, size.Height];
        foreach (var w in walls)
        {
            var (x0, y0, x1, y1) = Box(w);
            for (var x = Math.Max(0, (int)x0 - 1); x < Math.Min(size.Width, x1 + 1); x++)
            {
                for (var y = Math.Max(0, (int)y0 - 1); y < Math.Min(size.Height, y1 + 1); y++)
                {
                    // One pixel more than the wall, so that corners a pixel apart do not leak.
                    closed[x, y] = true;
                }
            }
        }

        return closed;
    }

    /// <summary>A recess whose two side walls end together at the outside is a balcony: its open side is closed with a rail.</summary>
    private static List<Piece> Balconies(List<Piece> walls, bool[,] outside, (int Width, int Height) size, double scale)
    {
        var rails = new List<Piece>();
        var thickness = Math.Max(3, 0.1 / scale);
        foreach (var horizontal in new[] { false, true })
        {
            var sides = walls.Where(w => w.Horizontal == horizontal).OrderBy(w => w.Low).ToList();
            for (var i = 0; i < sides.Count; i++)
            {
                for (var j = i + 1; j < sides.Count; j++)
                {
                    var (a, b) = (sides[i], sides[j]);
                    var wide = (b.Low - a.High) * scale;
                    if (wide is < 0.8 or > MaxBalcony)
                    {
                        continue;
                    }

                    foreach (var start in new[] { true, false })
                    {
                        var (p, q) = start ? (a.From, b.From) : (a.To, b.To);
                        if (Math.Abs(p - q) > 4)
                        {
                            continue;
                        }

                        var edge = start ? Math.Max(p, q) : Math.Min(p, q) - thickness;
                        int u = (int)((a.High + b.Low) / 2), v = (int)(edge + (start ? thickness * 2 : -thickness));
                        if (!At(outside, horizontal ? v : u, horizontal ? u : v))
                        {
                            continue;
                        }

                        var rail = new Piece { Horizontal = !horizontal, Low = edge, High = edge + thickness, From = (a.Low + a.High) / 2, To = (b.Low + b.High) / 2 };
                        rail.Gaps.Add((a.High + 1, b.Low - 1));
                        // Only what this rail alone closes, and no more than a balcony is.
                        var closed = Outside([.. walls, .. rails, rail], size);
                        var gained = 0;
                        for (var x = 0; x < size.Width; x++)
                        {
                            for (var y = 0; y < size.Height; y++)
                            {
                                gained += outside[x, y] && !closed[x, y] ? 1 : 0;
                            }
                        }

                        if (!At(closed, horizontal ? v : u, horizontal ? u : v) && gained * scale * scale is >= 1 and <= 25)
                        {
                            rails.Add(rail);
                        }
                    }
                }
            }
        }

        return rails;
    }

    /// <summary>
    /// Finds the balconies behind walls: small spaces open to the outside over their whole width, with a way in from the
    /// plan. Sets what their openings are, and returns the middle of each.
    /// </summary>
    private static List<(double X, double Y)> OpenSpaces(List<Piece> walls, Dictionary<(Piece, double), TracedKind> kinds, bool[,] outside, double scale)
    {
        const double Narrowest = 1.2, Largest = 15, WholeWidth = 0.9;
        var found = new List<(double X, double Y)>();
        var size = (Width: outside.GetLength(0), Height: outside.GetLength(1));
        var closed = Closed(walls, size);
        foreach (var w in walls)
        {
            foreach (var g in w.Gaps.Where(g => kinds[(w, g.From)] is TracedKind.Window or TracedKind.Balcony && (g.To - g.From) * scale >= Narrowest))
            {
                var middle = (g.From + g.To) / 2;
                var across = At(outside, w, middle, w.Low - 4) ? w.High + 4 : w.Low - 4;
                var (x, y) = w.Horizontal ? ((int)middle, (int)across) : ((int)across, (int)middle);
                if (At(outside, x, y) || At(closed, x, y))
                {
                    continue;
                }

                var space = new HashSet<(int X, int Y)> { (x, y) };
                var next = new Stack<(int X, int Y)>(space);
                while (next.TryPop(out var at) && space.Count * scale * scale <= Largest)
                {
                    foreach (var to in new[] { (at.X + 1, at.Y), (at.X - 1, at.Y), (at.X, at.Y + 1), (at.X, at.Y - 1) })
                    {
                        if (!At(closed, to.Item1, to.Item2) && space.Add(to))
                        {
                            next.Push(to);
                        }
                    }
                }

                var wide = w.Horizontal ? space.Max(p => p.X) - space.Min(p => p.X) : space.Max(p => p.Y) - space.Min(p => p.Y);
                if (space.Count * scale * scale is < 1 or > Largest || g.To - g.From < wide * WholeWidth)
                {
                    continue;
                }

                var ways = walls.SelectMany(o => o.Gaps.Select(h => (Wall: o, h.From, Middle: (h.From + h.To) / 2)))
                    .Where(o => kinds[(o.Wall, o.From)] is TracedKind.Door or TracedKind.Passage)
                    .Where(o => new[] { o.Wall.Low - 4, o.Wall.High + 4 }.Any(c => space.Contains(o.Wall.Horizontal ? ((int)o.Middle, (int)c) : ((int)c, (int)o.Middle)))).ToList();
                if (ways.Count == 0)
                {
                    continue;
                }

                kinds[(w, g.From)] = TracedKind.Balcony;
                foreach (var way in ways)
                {
                    kinds[(way.Wall, way.From)] = TracedKind.Door;
                }

                found.Add((space.Average(p => p.X), space.Average(p => p.Y)));
            }
        }

        return found;
    }

    private static bool At(bool[,] grid, Piece wall, double along, double across) => wall.Horizontal ? At(grid, (int)along, (int)across) : At(grid, (int)across, (int)along);

    private static bool At(bool[,] grid, int x, int y) => x < 0 || y < 0 || x >= grid.GetLength(0) || y >= grid.GetLength(1) || grid[x, y];

    // ---- What each opening is ----

    private static Dictionary<(Piece, double), TracedKind> Kinds(Picture picture, List<Piece> walls, List<Piece> balconies, bool[,] open, bool[,] outside, Color color, double scale)
    {
        var kinds = new Dictionary<(Piece, double), TracedKind>();
        ((Piece, double) Key, double Dark)? entrance = null;
        foreach (var w in walls)
        {
            foreach (var g in w.Gaps)
            {
                if (balconies.Contains(w))
                {
                    kinds[(w, g.From)] = TracedKind.Balcony;
                    continue;
                }

                var middle = (g.From + g.To) / 2;
                bool Is(bool[,] grid, double across) => At(grid, w, middle, across);
                bool Out(double across) => Is(outside, across);
                var (before, after) = (Out(w.Low - 4), Out(w.High + 4));
                var wide = (g.To - g.From) * scale;
                if (!before && !after)
                {
                    // Out to a balcony even a wide opening is a door.
                    var balcony = Is(open, w.Low - 4) || Is(open, w.High + 4);
                    kinds[(w, g.From)] = wide <= WidestDoor || balcony ? TracedKind.Door : TracedKind.Passage;
                    continue;
                }

                kinds[(w, g.From)] = TracedKind.Window;
                // The entrance: a dark leaf standing open inside. A window's frame is dark too, but thin.
                var deep = g.To - g.From;
                double from = after ? w.Low - deep : w.High, dark = 0, all = 0;
                for (var a = (int)g.From; a < g.To; a++)
                {
                    for (var c = (int)from; c < from + deep; c++)
                    {
                        var (x, y) = w.Horizontal ? (a, c) : (c, a);
                        if (x < 0 || y < 0 || x >= picture.Width || y >= picture.Height)
                        {
                            continue;
                        }

                        all++;
                        var i = ((y * picture.Width) + x) * 3;
                        dark += (picture.Rgb[i] + picture.Rgb[i + 1] + picture.Rgb[i + 2]) / 3 < Math.Max(70, color.Light - 30) ? 1 : 0;
                    }
                }

                if (wide is >= 0.75 and <= 1.5 && dark / Math.Max(1, all) is var share and > 0.1 && share > (entrance?.Dark ?? 0))
                {
                    entrance = ((w, g.From), share);
                }
            }
        }

        if (entrance is { } door)
        {
            kinds[door.Key] = TracedKind.Door;
        }

        return kinds;
    }
}

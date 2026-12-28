using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using BuildingEngine.Documents.Pictures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildingEngine.Documents.Tests;

public sealed class PictureTests
{
    /// <summary>A sales rendering of a furnished flat, 89.992 m2 with its walls and balcony, about 11.92 x 7.75 m.</summary>
    private static byte[] RenderedFlat() => File.ReadAllBytes(ContractSchemas.Fixture("pictures/rendered-flat.jpg"));

    private static Tracing Trace(byte[] file, double? area = null, double? width = null)
    {
        using var stream = new MemoryStream(file);
        return WallTracer.Trace(Picture.Read(stream), area, width);
    }

    [Fact]
    public void Finds_the_walls_and_openings_of_a_rendered_flat_and_nothing_of_its_furniture()
    {
        var tracing = Trace(RenderedFlat(), area: 89.992);
        var metres = Math.Sqrt(89.992 / tracing.OutlineArea);

        // 7 level and 9 upright walls; the 8 doors and passages but one, that stands between door posts with no wall beside it.
        Assert.Equal(7, tracing.Walls.Count(w => w.Horizontal));
        Assert.Equal(9, tracing.Walls.Count(w => !w.Horizontal));
        var openings = tracing.Walls.SelectMany(w => w.Openings).ToList();
        Assert.Equal(5, openings.Count(o => o.Kind is TracedKind.Window or TracedKind.Balcony));
        Assert.Equal(7, openings.Count(o => o.Kind == TracedKind.Door));
        Assert.Equal(1, openings.Count(o => o.Kind == TracedKind.Passage));

        // The balcony is the recess at the top left: open over its whole width, and one goes out to it by a door.
        Assert.Equal(1, openings.Count(o => o.Kind == TracedKind.Balcony));
        var balcony = Assert.Single(tracing.Balconies);
        Assert.InRange((balcony.X - tracing.Left) * metres, 0.8, 1.7);
        Assert.InRange((balcony.Y - tracing.Top) * metres, 0.4, 1.3);

        // Measured by hand on the picture: 11.92 m wide and 7.75 m deep, the outer walls 25 to 40 cm, the inner ones 14 to 21.
        Assert.InRange((tracing.Right - tracing.Left) * metres, 11.8, 12.05);
        Assert.InRange((tracing.Bottom - tracing.Top) * metres, 7.65, 7.9);
        Assert.All(tracing.Walls, w => Assert.InRange(w.Thickness * metres, 0.11, 0.45));

        // The entrance is told from the windows by its dark leaf, and opens into the flat.
        var bottom = tracing.Walls.Where(w => w.Horizontal).MaxBy(w => w.Low)!;
        var entrance = Assert.Single(bottom.Openings);
        Assert.Equal(TracedKind.Door, entrance.Kind);
        Assert.True(entrance.IntoLow);
    }

    [Fact]
    public void Reads_black_walls_and_measures_them_by_the_plans_width()
    {
        // 10 x 6 m at 50 pixels a metre, walls of 30 cm, a partition of 14 cm with a door of 90 cm, a window of 1.5 m.
        var drawing = new Drawing(600, 400);
        drawing.Fill(50, 50, 500, 15).Fill(50, 335, 500, 15).Fill(50, 50, 15, 300).Fill(535, 50, 15, 300);
        drawing.Fill(300, 50, 7, 300).Clear(300, 150, 7, 45).Clear(120, 50, 75, 15);
        drawing.Fill(120, 56, 75, 1); // the window's glass

        using var stream = new MemoryStream(drawing.Png());
        var tracing = Trace(drawing.Png(), width: 10);
        var page = PicturePage.Read(stream, null, 10);

        Assert.Equal(5, tracing.Walls.Count);
        var door = Assert.Single(tracing.Walls.Single(w => !w.Horizontal && w.Openings.Count > 0).Openings);
        Assert.Equal(TracedKind.Door, door.Kind);
        Assert.Equal(150, door.From, 1.0);
        Assert.Equal(195, door.To, 1.0);
        var window = Assert.Single(tracing.Walls.Single(w => w.Horizontal && w.Openings.Count > 0).Openings);
        Assert.Equal(TracedKind.Window, window.Kind);

        // 10 m at 1:100 are 283.5 points.
        var walls = page.Segments.Where(s => page.LayerOf(s) == "A-WALL").ToList();
        Assert.Equal(283.5, walls.Max(s => Math.Max(s.X1, s.X2)) - walls.Min(s => Math.Min(s.X1, s.X2)), 0.5);
    }

    [Fact]
    public void Closes_the_open_side_of_a_balcony()
    {
        // A flat of 10 x 6 m and, on its top wall, two side walls 3 m apart that end together 1.5 m out.
        var drawing = new Drawing(600, 500);
        drawing.Fill(50, 150, 500, 15).Fill(50, 435, 500, 15).Fill(50, 150, 15, 300).Fill(535, 150, 15, 300).Fill(300, 150, 10, 300);
        drawing.Fill(100, 75, 12, 90).Fill(262, 75, 12, 90).Clear(150, 150, 60, 15);

        var tracing = Trace(drawing.Png(), width: 10);

        var rail = Assert.Single(tracing.Walls, w => w.Openings.Any(o => o.Kind == TracedKind.Balcony));
        Assert.True(rail.Horizontal);
        Assert.Equal(75, rail.Low, 1.0);
        // The way out to it is a door although it is wider than one.
        var top = tracing.Walls.Single(w => w.Horizontal && Math.Abs(w.Low - 150) < 2);
        Assert.Equal(TracedKind.Door, Assert.Single(top.Openings).Kind);
        Assert.Single(tracing.Balconies);
    }

    [Fact]
    public void A_small_room_with_a_window_is_no_balcony()
    {
        // A bathroom of 2 x 2 m with a window of 1.3 m and a door.
        var drawing = new Drawing(600, 400);
        drawing.Fill(50, 50, 500, 15).Fill(50, 335, 500, 15).Fill(50, 50, 15, 300).Fill(535, 50, 15, 300);
        drawing.Fill(165, 50, 8, 116).Fill(50, 158, 123, 8).Clear(82, 50, 65, 15).Clear(100, 158, 42, 8);

        var tracing = Trace(drawing.Png(), width: 10);

        Assert.Empty(tracing.Balconies);
        Assert.Single(tracing.Walls.SelectMany(w => w.Openings), o => o.Kind == TracedKind.Window);
    }

    [Fact]
    public void A_corridor_between_two_walls_is_no_opening()
    {
        // Partitions above and below a corridor of 1.2 m stand in line; the corridor's walls run past them.
        var drawing = new Drawing(600, 400);
        drawing.Fill(50, 50, 500, 15).Fill(50, 335, 500, 15).Fill(50, 50, 15, 300).Fill(535, 50, 15, 300);
        drawing.Fill(50, 160, 500, 8).Fill(50, 228, 500, 8).Fill(300, 50, 8, 115).Fill(300, 230, 8, 115);

        Assert.Empty(Trace(drawing.Png(), width: 10).Walls.SelectMany(w => w.Openings));
    }

    [Theory]
    [InlineData(null, null, "no scale")]
    [InlineData(5d, null, "from 10 to 5000")]
    [InlineData(null, 500d, "from 10 to 5000")]
    [InlineData(90d, null, "No walls")]
    public void Says_why_a_picture_cannot_be_used(double? area, double? width, string reason)
    {
        using var blank = new MemoryStream(new Drawing(300, 200).Png());
        var refused = Assert.Throws<PictureRejectedException>(() => PicturePage.Read(blank, area, width));
        Assert.Contains(reason, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stores_a_picture_as_a_page_with_its_scale_and_another_measure_as_another_document()
    {
        var storage = Path.Combine(Path.GetTempPath(), "engine-documents-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Storage:Path", storage));
            using var client = factory.CreateClient();
            async Task<HttpResponseMessage> Send(byte[] bytes, string? area)
            {
                using var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", "flat.jpg" } };
                if (area is not null)
                {
                    form.Add(new StringContent(area), "areaM2");
                }

                return await client.PostAsync("/api/v1/documents", form);
            }

            using var created = await Send(RenderedFlat(), "89.992");
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var document = await created.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal(100, document!["scaleRatio"]!.GetValue<int>());
            var page = await client.GetFromJsonAsync<JsonObject>($"/api/v1/documents/{document["id"]!.GetValue<Guid>()}/pages/1/vector");
            ContractSchemas.AssertValid("vector-page.v1.schema.json", page);

            Assert.Equal("Ballkon", Assert.Single(page!["texts"]!.AsArray())![0]!.GetValue<string>());

            using var again = await Send(RenderedFlat(), "89.992");
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            using var other = await Send(RenderedFlat(), "95");
            Assert.Equal(HttpStatusCode.Created, other.StatusCode);
            using var without = await Send(RenderedFlat(), null);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, without.StatusCode);
            using var broken = await Send([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3], "90");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, broken.StatusCode);
            using var cut = await Send(RenderedFlat()[..200], "90");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, cut.StatusCode);
        }
        finally
        {
            if (Directory.Exists(storage))
            {
                Directory.Delete(storage, recursive: true);
            }
        }
    }

    /// <summary>Black on white, as a PNG.</summary>
    private sealed class Drawing(int width, int height)
    {
        private readonly bool[,] ink = new bool[width, height];

        public Drawing Fill(int x, int y, int w, int h) => Set(x, y, w, h, true);

        public Drawing Clear(int x, int y, int w, int h) => Set(x, y, w, h, false);

        private Drawing Set(int x, int y, int w, int h, bool on)
        {
            for (var i = x; i < x + w; i++)
            {
                for (var j = y; j < y + h; j++)
                {
                    ink[i, j] = on;
                }
            }

            return this;
        }

        public byte[] Png()
        {
            using var file = new MemoryStream();
            file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            var header = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
            header[8] = 8; // bits; colour type 0 is grey
            Chunk("IHDR", header);
            using var rows = new MemoryStream();
            using (var zip = new ZLibStream(rows, CompressionLevel.Fastest, leaveOpen: true))
            {
                for (var y = 0; y < height; y++)
                {
                    zip.WriteByte(0);
                    for (var x = 0; x < width; x++)
                    {
                        zip.WriteByte(ink[x, y] ? (byte)0 : (byte)255);
                    }
                }
            }

            Chunk("IDAT", rows.ToArray());
            Chunk("IEND", []);
            return file.ToArray();

            void Chunk(string type, byte[] data)
            {
                byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
                var number = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
                file.Write(number);
                file.Write(body);
                BinaryPrimitives.WriteUInt32BigEndian(number, Crc(body));
                file.Write(number);
            }
        }

        private static uint Crc(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++)
                {
                    crc = (crc & 1) == 1 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
                }
            }

            return ~crc;
        }
    }
}

using System.Text.Json;

namespace BuildingEngine.Documents.Vectors;

/// <summary>Writes and reads a <see cref="VectorPage"/> in the vector-page v1 contract (contracts/vector-page.v1.schema.json).</summary>
public static class VectorPageJson
{
    public static async Task WriteAsync(VectorPage page, Stream destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        await using var w = new Utf8JsonWriter(destination);
        w.WriteStartObject();
        w.WriteNumber("number", page.Number);
        w.WriteNumber("width", Round(page.Width));
        w.WriteNumber("height", Round(page.Height));
        w.WriteNumber("rotation", ((page.Rotation % 360) + 360) % 360);
        w.WriteStartArray("layers");
        foreach (var layer in page.Layers)
        {
            w.WriteStringValue(layer);
        }

        w.WriteEndArray();
        w.WriteStartArray("segments");
        foreach (var s in page.Segments)
        {
            w.WriteStartArray();
            w.WriteNumberValue(Round(s.X1));
            w.WriteNumberValue(Round(s.Y1));
            w.WriteNumberValue(Round(s.X2));
            w.WriteNumberValue(Round(s.Y2));
            w.WriteNumberValue(Round(s.Width));
            w.WriteNumberValue((s.IsCurve ? 1 : 0) + (s.IsFilled ? 2 : 0));
            w.WriteNumberValue(s.Layer >= 0 && s.Layer < page.Layers.Count ? s.Layer : -1);
            w.WriteEndArray();
        }

        w.WriteEndArray();
        w.WriteStartArray("texts");
        foreach (var t in page.Texts)
        {
            w.WriteStartArray();
            w.WriteStringValue(t.Text);
            w.WriteNumberValue(Round(t.X));
            w.WriteNumberValue(Round(t.Y));
            w.WriteNumberValue(Round(t.Width));
            w.WriteNumberValue(Round(t.Height));
            w.WriteNumberValue(Round(t.Angle));
            w.WriteEndArray();
        }

        w.WriteEndArray();
        w.WriteEndObject();
        await w.FlushAsync(ct);
    }

    public static VectorPage Read(JsonElement root)
    {
        var segments = root.GetProperty("segments").EnumerateArray().Select(a =>
        {
            var flags = a[5].GetInt32();
            return new Segment(a[0].GetDouble(), a[1].GetDouble(), a[2].GetDouble(), a[3].GetDouble(), a[4].GetDouble(), (flags & 1) != 0, (flags & 2) != 0, a[6].GetInt32());
        }).ToList();
        var texts = root.GetProperty("texts").EnumerateArray()
            .Select(a => new TextRun(a[0].GetString() ?? string.Empty, a[1].GetDouble(), a[2].GetDouble(), a[3].GetDouble(), a[4].GetDouble(), a[5].GetDouble()))
            .ToList();
        return new VectorPage(root.GetProperty("number").GetInt32(), root.GetProperty("width").GetDouble(), root.GetProperty("height").GetDouble(),
            root.GetProperty("rotation").GetInt32(), segments, texts)
        {
            Layers = root.GetProperty("layers").EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList(),
        };
    }

    /// <summary>A hundredth of a point (about 3.5 µm on paper) is far below drawing precision.</summary>
    private static double Round(double value) => Math.Round(value, 2);
}

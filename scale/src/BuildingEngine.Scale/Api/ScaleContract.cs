using System.Text.Json;
using BuildingEngine.Scale.Input;
using BuildingEngine.Scale.Reading;

namespace BuildingEngine.Scale.Api;

/// <summary>Request to <c>POST /api/v1/scale/resolve</c>: a vector-page v1.</summary>
public sealed record ResolveScaleRequest(JsonElement Page);

public sealed record DimensionDto(string Text, double DrawnLengthPoints, double ValueMeters, double ImpliedRatio, bool Agrees, IReadOnlyList<int> FittingRatios);

/// <summary>The scale-resolution v1 contract (contracts/scale-resolution.v1.schema.json).</summary>
public sealed record ScaleResolutionDto(
    string Outcome,
    int? Ratio,
    string? Scale,
    double? MetersPerPoint,
    IReadOnlyList<int> NoteRatios,
    int? SuggestedRatio,
    int SuggestedAgreeing,
    IReadOnlyList<DimensionDto> Dimensions,
    string? Issue)
{
    public static ScaleResolutionDto From(ScaleResolution r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new ScaleResolutionDto(
            r.Outcome == ScaleOutcome.Established ? "established" : "unresolved",
            r.Ratio,
            r.Ratio is { } ratio ? $"1:{ratio}" : null,
            r.MetersPerPoint,
            r.NoteRatios,
            r.SuggestedRatio,
            r.SuggestedAgreeing,
            r.Dimensions.Select(d => new DimensionDto(d.Text, Math.Round(d.DrawnLengthPoints, 2), Math.Round(d.ValueMeters, 4), Math.Round(d.ImpliedRatio, 2), d.Agrees, d.FittingRatios)).ToList(),
            r.Issue);
    }
}

/// <summary>Reads a vector-page v1 document.</summary>
public static class VectorPageReader
{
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
}

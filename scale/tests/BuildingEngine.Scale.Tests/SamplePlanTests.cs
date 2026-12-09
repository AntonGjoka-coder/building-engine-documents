using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildingEngine.Scale.Tests;

/// <summary>
/// The service on the sample plans in tests/fixtures/plans, with the vector pages the Documents service made of them
/// (recorded with tools/step-inputs/record.sh). The answer must be BluepriceAPI's (recorded with
/// tools/blueprice-baseline), except on the rotated page, where Blueprice reads no note at all.
/// </summary>
public sealed class SamplePlanTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private async Task<JsonObject> ResolveAsync(string plan)
    {
        var page = JsonNode.Parse(await File.ReadAllTextAsync(ContractSchemas.Fixture($"plans/{plan}.vector.json")));
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/scale/resolve", new { page });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonObject>();
        ContractSchemas.AssertValid("scale-resolution.v1.schema.json", body);
        return body!;
    }

    [Theory]
    [InlineData("flat-1-100")]
    [InlineData("house-1-50-page-2")]
    [InlineData("openings-1-50")]
    [InlineData("dimensions-1-50")]
    public async Task Reads_the_scale_blueprice_reads(string plan)
    {
        var found = await ResolveAsync(plan);
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(ContractSchemas.Fixture($"plans/{plan}.blueprice.json")))!["scale"]!;

        Assert.Equal(expected["outcome"]!.GetValue<string>().ToLowerInvariant(), found["outcome"]!.GetValue<string>());
        Assert.Equal(expected["ratio"]?.GetValue<int>(), found["ratio"]?.GetValue<int>());
        Assert.Equal(expected["noteRatios"]!.AsArray().Select(r => r!.GetValue<int>()), found["noteRatios"]!.AsArray().Select(r => r!.GetValue<int>()));
        Assert.Equal(expected["issue"]?.GetValue<string>(), found["issue"]?.GetValue<string>());

        static IEnumerable<string> Agreeing(JsonNode n) => n["dimensions"]!.AsArray().Where(d => d!["agrees"]!.GetValue<bool>()).Select(d => d!["text"]!.GetValue<string>()).Order();
        Assert.Equal(Agreeing(expected), Agreeing(found));
    }

    [Fact]
    public async Task Establishes_1_50_on_the_dimensions_plan_from_cm_m_and_mm()
    {
        var found = await ResolveAsync("dimensions-1-50");

        Assert.Equal("1:50", found["scale"]!.GetValue<string>());
        Assert.Equal(50 * 25.4 / 72 / 1000, found["metersPerPoint"]!.GetValue<double>(), 9);
        Assert.Equal(["1.20", "2400", "5,75", "625"], found["dimensions"]!.AsArray().Where(d => d!["agrees"]!.GetValue<bool>()).Select(d => d!["text"]!.GetValue<string>()).Order());
    }

    [Fact]
    public async Task Reads_the_same_scale_on_a_rotated_page_where_blueprice_reads_none()
    {
        var blueprice = JsonNode.Parse(await File.ReadAllTextAsync(ContractSchemas.Fixture("plans/dimensions-1-50-rotated.blueprice.json")))!["scale"]!;
        Assert.Equal("Unresolved", blueprice["outcome"]!.GetValue<string>());

        var found = await ResolveAsync("dimensions-1-50-rotated");

        // The letters PdfPig gives one by one are joined, so the note and the numbers are read whole; the vertical
        // "425" turned upright by the page rotation is read too.
        Assert.Equal("1:50", found["scale"]!.GetValue<string>());
        Assert.Equal(["1.20", "2400", "425", "5,75", "625"], found["dimensions"]!.AsArray().Where(d => d!["agrees"]!.GetValue<bool>()).Select(d => d!["text"]!.GetValue<string>()).Order());
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildingEngine.Scale.Tests;

public sealed class ScaleApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static JsonObject VectorPage()
    {
        var a = Drawing.Dimension("420", 4.2, 100, 100, 300);
        var b = Drawing.Dimension("3,50", 3.5, 100, 100, 500);
        var segments = new JsonArray();
        foreach (var s in new[] { a.Line, b.Line })
        {
            segments.Add(new JsonArray(s.X1, s.Y1, s.X2, s.Y2, s.Width, 0, -1));
        }

        var texts = new JsonArray();
        foreach (var t in new[] { a.Text, b.Text, Drawing.Word("1:100", 900, 800) })
        {
            texts.Add(new JsonArray(t.Text, t.X, t.Y, t.Width, t.Height, t.Angle));
        }

        return new JsonObject
        {
            ["number"] = 1, ["width"] = 1190.55, ["height"] = 841.89, ["rotation"] = 0,
            ["layers"] = new JsonArray(), ["segments"] = segments, ["texts"] = texts,
        };
    }

    [Fact]
    public void The_test_page_is_a_valid_vector_page()
    {
        ContractSchemas.AssertValid("vector-page.v1.schema.json", VectorPage());
    }

    [Fact]
    public async Task Resolves_the_scale_and_answers_in_the_scale_resolution_contract()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/scale/resolve", new { page = VectorPage() });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>();
        ContractSchemas.AssertValid("scale-resolution.v1.schema.json", body);
        Assert.Equal("established", body!["outcome"]!.GetValue<string>());
        Assert.Equal("1:100", body["scale"]!.GetValue<string>());
        Assert.Equal(0.0352778, body["metersPerPoint"]!.GetValue<double>(), 6);
        Assert.Equal(2, body["dimensions"]!.AsArray().Count(d => d!["agrees"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task Says_why_when_the_scale_is_not_known()
    {
        using var client = factory.CreateClient();
        var page = VectorPage();
        page["texts"]!.AsArray().RemoveAt(2);

        var body = await (await client.PostAsJsonAsync("/api/v1/scale/resolve", new { page })).Content.ReadFromJsonAsync<JsonObject>();

        ContractSchemas.AssertValid("scale-resolution.v1.schema.json", body);
        Assert.Equal("unresolved", body!["outcome"]!.GetValue<string>());
        Assert.Null(body["metersPerPoint"]);
        Assert.Contains("No scale note", body["issue"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refuses_a_page_that_is_not_a_vector_page()
    {
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/scale/resolve", new { page = new { number = 1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/scale/resolve", new { })).StatusCode);
    }

    [Fact]
    public async Task Answers_its_health_check()
    {
        using var client = factory.CreateClient();

        Assert.Equal("scale", (await client.GetFromJsonAsync<JsonObject>("/health"))!["service"]!.GetValue<string>());
    }
}

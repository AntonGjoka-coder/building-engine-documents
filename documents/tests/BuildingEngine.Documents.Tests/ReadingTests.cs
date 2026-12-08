using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildingEngine.Documents.Tests;

/// <summary>What the Documents service reads from the sample plans in tests/fixtures/plans.</summary>
public sealed class ReadingTests : IDisposable
{
    private readonly string storage = Path.Combine(Path.GetTempPath(), "engine-documents-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(storage))
        {
            Directory.Delete(storage, recursive: true);
        }
    }

    private WebApplicationFactory<Program> Service(long? maxUploadBytes = null) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("Storage:Path", storage);
        if (maxUploadBytes is { } max)
        {
            b.UseSetting("Storage:MaxUploadBytes", max.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    });

    private static MultipartFormDataContent Upload(byte[] bytes, string name)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", name } };
    }

    private static async Task<Guid> UploadFixture(HttpClient client, string plan)
    {
        using var form = Upload(await File.ReadAllBytesAsync(ContractSchemas.Fixture($"plans/{plan}.pdf")), $"{plan}.pdf");
        var response = await client.PostAsync("/api/v1/documents", form);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();
    }

    [Fact]
    public async Task Reads_every_page_of_a_drawing_set_with_its_cad_layers()
    {
        await using var service = Service();
        using var client = service.CreateClient();
        var id = await UploadFixture(client, "house-1-50-page-2");

        var info = await client.GetFromJsonAsync<JsonObject>($"/api/v1/documents/{id}");
        Assert.Equal(2, info!["pageCount"]!.GetValue<int>());

        var title = await client.GetFromJsonAsync<JsonObject>($"/api/v1/documents/{id}/pages/1/vector");
        ContractSchemas.AssertValid("vector-page.v1.schema.json", title);
        Assert.Empty(title!["segments"]!.AsArray());
        Assert.Contains(title["texts"]!.AsArray(), t => t![0]!.GetValue<string>() == "ZBATIMI");

        var plan = await client.GetFromJsonAsync<JsonObject>($"/api/v1/documents/{id}/pages/2/vector");
        ContractSchemas.AssertValid("vector-page.v1.schema.json", plan);
        Assert.Equal(["A-WALL", "A-FURN", "S-GRID-AXES"], plan!["layers"]!.AsArray().Select(l => l!.GetValue<string>()));
        var layerOf = plan["segments"]!.AsArray().Select(s => s![6]!.GetValue<int>()).ToList();
        Assert.All(layerOf, l => Assert.InRange(l, 0, 2));
        Assert.Equal(6, layerOf.Count(l => l == 1)); // the furniture lines
    }

    [Fact]
    public async Task A_rotated_page_is_served_as_it_is_displayed()
    {
        await using var service = Service();
        using var client = service.CreateClient();
        var id = await UploadFixture(client, "flat-1-100-rotated");

        var page = await client.GetFromJsonAsync<JsonObject>($"/api/v1/documents/{id}/pages/1/vector");

        Assert.Equal(90, page!["rotation"]!.GetValue<int>());
        Assert.Equal(841.89, page["width"]!.GetValue<double>(), 2);
        Assert.Equal(1190.55, page["height"]!.GetValue<double>(), 2);
        // Every line lies on the page as displayed (BluepriceAPI's reader turned rotated pages twice, off the page).
        var segments = page["segments"]!.AsArray();
        Assert.All(segments, s =>
        {
            Assert.InRange(s![0]!.GetValue<double>(), 0, 841.89);
            Assert.InRange(s[1]!.GetValue<double>(), 0, 1190.55);
            Assert.InRange(s[2]!.GetValue<double>(), 0, 841.89);
            Assert.InRange(s[3]!.GetValue<double>(), 0, 1190.55);
        });

        // Words written along the paper read up the page once it is turned.
        Assert.All(page["texts"]!.AsArray(), t => Assert.Equal(90, t![5]!.GetValue<double>(), 1));
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused_and_nothing_is_kept()
    {
        await using var service = Service(maxUploadBytes: 1000);
        using var client = service.CreateClient();

        using var form = Upload(await File.ReadAllBytesAsync(ContractSchemas.Fixture("plans/flat-1-100.pdf")), "flat.pdf");
        var response = await client.PostAsync("/api/v1/documents", form);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("larger than", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(storage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("%PDF")]
    [InlineData("%PDF-1.7 but nothing after it")]
    public async Task Empty_cut_off_and_broken_pdfs_are_refused(string content)
    {
        await using var service = Service();
        using var client = service.CreateClient();

        using var form = Upload(System.Text.Encoding.ASCII.GetBytes(content), "broken.pdf");
        var response = await client.PostAsync("/api/v1/documents", form);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.False(Directory.Exists(storage) && Directory.EnumerateDirectories(storage).Any());
    }

    [Fact]
    public async Task Stored_documents_are_still_there_after_a_restart()
    {
        Guid id;
        await using (var first = Service())
        {
            using var client = first.CreateClient();
            id = await UploadFixture(client, "flat-1-100");
        }

        await using var second = Service();
        using var again = second.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync($"/api/v1/documents/{id}/pages/1/vector")).StatusCode);
        Assert.Equal(id, await UploadFixture(again, "flat-1-100"));
    }

    [Fact]
    public async Task The_same_file_uploaded_twice_at_once_is_stored_once()
    {
        await using var service = Service();
        using var client = service.CreateClient();

        var ids = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => UploadFixture(client, "flat-1-100")));

        Assert.Single(ids.Distinct());
        Assert.Single(Directory.EnumerateDirectories(storage));
    }
}

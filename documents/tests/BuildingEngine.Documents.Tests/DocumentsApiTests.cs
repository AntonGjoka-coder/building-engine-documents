using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildingEngine.Documents.Tests;

public sealed class DocumentsApiTests : IDisposable
{
    private readonly string storage = Path.Combine(Path.GetTempPath(), "engine-documents-" + Guid.NewGuid().ToString("N"));
    private readonly WebApplicationFactory<Program> factory;

    public DocumentsApiTests()
    {
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Storage:Path", storage));
    }

    public void Dispose()
    {
        factory.Dispose();
        if (Directory.Exists(storage))
        {
            Directory.Delete(storage, recursive: true);
        }
    }

    private static MultipartFormDataContent Upload(byte[] bytes, string name)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", name } };
    }

    private static byte[] SamplePlan() => File.ReadAllBytes(ContractSchemas.Fixture("plans/flat-1-100.pdf"));

    [Fact]
    public async Task Stores_a_pdf_and_serves_its_pages_in_the_vector_page_contract()
    {
        using var client = factory.CreateClient();

        using var upload = Upload(SamplePlan(), "flat-1-100.pdf");
        var created = await client.PostAsync("/api/v1/documents", upload);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = await created.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, document!["pageCount"]!.GetValue<int>());
        Assert.False(document["duplicate"]!.GetValue<bool>());
        var id = document["id"]!.GetValue<Guid>();

        var page = await client.GetFromJsonAsync<JsonObject>($"/api/v1/documents/{id}/pages/1/vector");
        ContractSchemas.AssertValid("vector-page.v1.schema.json", page);
        Assert.Equal(1190.55, page!["width"]!.GetValue<double>(), 2);
        var segments = page["segments"]!.AsArray();
        Assert.True(segments.Count > 50);
        Assert.Contains(segments, s => (s![5]!.GetValue<int>() & 1) == 1); // the door swing is a curve
        Assert.Contains(page["texts"]!.AsArray(), t => t![0]!.GetValue<string>() == "Kuzhina");
    }

    [Fact]
    public async Task The_same_file_uploaded_again_is_the_same_document()
    {
        using var client = factory.CreateClient();

        using var first = Upload(SamplePlan(), "a.pdf");
        using var second = Upload(SamplePlan(), "b.pdf");
        var a = await (await client.PostAsync("/api/v1/documents", first)).Content.ReadFromJsonAsync<JsonObject>();
        var response = await client.PostAsync("/api/v1/documents", second);
        var b = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(b!["duplicate"]!.GetValue<bool>());
        Assert.Equal(a!["id"]!.GetValue<Guid>(), b["id"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task Refuses_files_that_are_not_pdfs()
    {
        using var client = factory.CreateClient();

        using var upload = Upload("not a drawing"u8.ToArray(), "notes.pdf");
        var response = await client.PostAsync("/api/v1/documents", upload);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.False(Directory.Exists(storage) && Directory.EnumerateDirectories(storage).Any());
    }

    [Fact]
    public async Task Unknown_documents_and_pages_are_not_found()
    {
        using var client = factory.CreateClient();
        using var upload = Upload(SamplePlan(), "flat.pdf");
        var id = (await (await client.PostAsync("/api/v1/documents", upload)).Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/documents/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/documents/{id}/pages/2/vector")).StatusCode);
    }
}

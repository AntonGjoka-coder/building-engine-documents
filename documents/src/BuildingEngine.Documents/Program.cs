using BuildingEngine.Documents.Storage;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<StorageOptions>().Bind(builder.Configuration.GetSection("Storage"));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<StorageOptions>>().Value);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DocumentStore>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
// The transport limits leave room above the stored-file limit, so a file just too large gets a clear 422 from the store.
var maxUpload = builder.Configuration.GetValue("Storage:MaxUploadBytes", 100L * 1024 * 1024);
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxUpload + (1024 * 1024));
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = maxUpload + (2 * 1024 * 1024));

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseResponseCompression();
app.MapOpenApi();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "documents" }));

var documents = app.MapGroup("/api/v1/documents");

// A PDF, or a picture of a plan with the measure that gives its scale: the total area, or the overall width.
documents.MapPost("/", async (IFormFile file, [FromForm] double? areaM2, [FromForm] double? widthM, DocumentStore store, CancellationToken ct) =>
{
    try
    {
        await using var content = file.OpenReadStream();
        var stored = await store.SaveAsync(content, file.FileName, ct, areaM2, widthM);
        var body = new { stored.Document.Id, stored.Document.FileName, stored.Document.Sha256, stored.Document.Bytes, stored.Document.PageCount, stored.Duplicate, stored.Document.ScaleRatio };
        return stored.Duplicate ? Results.Ok(body) : Results.Created($"/api/v1/documents/{stored.Document.Id}", body);
    }
    catch (DocumentRejectedException e)
    {
        return Results.Problem(e.Message, statusCode: StatusCodes.Status422UnprocessableEntity, title: "Document rejected");
    }
}).DisableAntiforgery();

documents.MapGet("/{id:guid}", async (Guid id, DocumentStore store, CancellationToken ct) =>
    await store.GetAsync(id, ct) is { } info ? Results.Ok(info) : Results.Problem("No such document.", statusCode: StatusCodes.Status404NotFound));

documents.MapGet("/{id:guid}/pages/{number:int}/vector", async (Guid id, int number, DocumentStore store, CancellationToken ct) =>
    await store.OpenPageAsync(id, number, ct) is { } page
        ? Results.Stream(page, "application/json")
        : Results.Problem("No such document or page.", statusCode: StatusCodes.Status404NotFound));

app.Run();

/// <summary>Entry point, visible to the test projects' WebApplicationFactory.</summary>
public partial class Program;

namespace BuildingEngine.Documents
{
    /// <summary>Names this service's assembly for tests that host several services at once (every service has a Program).</summary>
    public sealed class DocumentsService;
}

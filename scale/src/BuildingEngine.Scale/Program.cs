using BuildingEngine.Scale.Api;
using BuildingEngine.Scale.Input;
using BuildingEngine.Scale.Reading;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
builder.Services.AddRequestDecompression();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 200L * 1024 * 1024);

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRequestDecompression();
app.UseResponseCompression();
app.MapOpenApi();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "scale" }));

// Stateless: a vector page in, its scale (or why it is not known) out. Nothing is stored.
app.MapPost("/api/v1/scale/resolve", (ResolveScaleRequest request) =>
{
    VectorPage page;
    try
    {
        page = VectorPageReader.Read(request.Page);
    }
    catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or FormatException)
    {
        return Results.Problem("page is not a vector-page v1 document.", statusCode: StatusCodes.Status400BadRequest);
    }

    return Results.Ok(ScaleResolutionDto.From(ScaleDecider.Resolve(page)));
});

app.Run();

/// <summary>Entry point, visible to the test projects' WebApplicationFactory.</summary>
public partial class Program;

namespace BuildingEngine.Scale
{
    /// <summary>Names this service's assembly for tests that host several services at once (every service has a Program).</summary>
    public sealed class ScaleService;
}

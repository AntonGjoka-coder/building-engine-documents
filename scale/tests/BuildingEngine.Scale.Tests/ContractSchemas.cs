using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace BuildingEngine.Scale.Tests;

/// <summary>The JSON Schemas in the repository's contracts/ folder, and the shared test fixtures.</summary>
internal static class ContractSchemas
{
    // A schema is registered by its $id when built, and may be built only once per process.
    private static readonly ConcurrentDictionary<string, Lazy<JsonSchema>> Loaded = new();

    public static JsonSchema Load(string fileName) => Loaded.GetOrAdd(fileName, f => new Lazy<JsonSchema>(() => Build(f))).Value;

    private static JsonSchema Build(string fileName) => JsonSchema.FromFile(Path.Combine(RepositoryRoot(), "contracts", fileName));

    /// <summary>A file under the repository's tests/fixtures folder.</summary>
    public static string Fixture(string relativePath) => Path.Combine(RepositoryRoot(), "tests", "fixtures", relativePath);

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "contracts")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("contracts/ not found above the test output.");
    }

    public static void AssertValid(string fileName, JsonNode? document)
    {
        var element = JsonSerializer.SerializeToElement(document);
        var result = Load(fileName).Evaluate(element, new EvaluationOptions { OutputFormat = OutputFormat.List });
        Assert.True(result.IsValid, JsonSerializer.Serialize(result));
    }
}

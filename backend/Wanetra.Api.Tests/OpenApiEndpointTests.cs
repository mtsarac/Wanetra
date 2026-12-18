using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wanetra.Api.Tests;

public class OpenApiEndpointTests(WanetraApiFactory factory) : IClassFixture<WanetraApiFactory>
{
    [Fact]
    public async Task OpenApi_document_describes_the_API()
    {
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/speedtests/run", out _));
        Assert.True(paths.TryGetProperty("/api/settings", out _));
    }

    [Fact]
    public async Task OpenApi_document_matches_the_checked_in_spec()
    {
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var served = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        served.Remove("servers");
        var checkedIn = JsonNode.Parse(
            await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "openapi", "v1.json")))!;

        Assert.True(
            JsonNode.DeepEquals(checkedIn, served),
            "openapi/v1.json is out of date. Run scripts/export-openapi.sh and commit the result.");
    }

    [Fact]
    public async Task OpenApi_document_models_requests_and_responses_accurately()
    {
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");
        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        var schemas = document["components"]!["schemas"]!;

        static string Types(JsonNode? schema) => schema!["type"]!.ToJsonString();
        Assert.Contains("string", Types(schemas["AlertRuleUpdateRequest"]!["properties"]!["minDownloadMbps"]));
        Assert.DoesNotContain("string", Types(schemas["SpeedTestResultResponse"]!["properties"]!["downloadMbps"]));
        Assert.Null(schemas["DeviceUpdateRequest"]!["required"]);
        Assert.Null(schemas["NotificationTestRequest"]!["required"]);

        Assert.NotNull(document["paths"]!["/api/alerts/rule"]!["put"]!["responses"]!["415"]);
        Assert.NotNull(document["paths"]!["/api/probes/targets"]!["post"]!["responses"]!["409"]);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Wanetra.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.Parent?.FullName
            ?? throw new InvalidOperationException("Could not find the repository root from the test output directory.");
    }
}

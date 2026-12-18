using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Wanetra.Api.Auth;

namespace Wanetra.Api.Tests;

public class WanetraApiFactory : WebApplicationFactory<Program>
{
    // Existing suites exercise the API directly; auth suites override this with an empty value.
    protected virtual string AuthSetting => "disabled";

    public string DataPath { get; } = Path.Combine(Path.GetTempPath(), $"wanetra-tests-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("WANETRA_DATA_PATH", DataPath);
        builder.UseSetting("WANETRA_AUTH", AuthSetting);
        // The probe loop would send real traffic from every test host; probe tests drive it by hand.
        builder.UseSetting("Probes:Enabled", "false");
    }

    public HttpClient CreateApiClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(AuthMiddleware.CsrfHeader, "1");
        return client;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        if (Directory.Exists(DataPath))
        {
            Directory.Delete(DataPath, recursive: true);
        }

        GC.SuppressFinalize(this);
    }
}

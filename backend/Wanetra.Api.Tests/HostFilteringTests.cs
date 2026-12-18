using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Wanetra.Api.Tests;

public class HostFilteringTests
{
    private sealed class AllowedHostsFactory(string extraHosts) : WanetraApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("WANETRA_ALLOWED_HOSTS", extraHosts);
        }
    }

    [Fact]
    public async Task Rejects_a_host_that_is_not_allowed()
    {
        await using var factory = new WanetraApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Host = "wanetra.example";

        var response = await client.GetAsync("/api/auth/status");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Accepts_localhost_loopback_and_hosts_from_the_environment_variable()
    {
        await using var factory = new AllowedHostsFactory(" wanetra.example:8080 ; 192.168.1.10 ");

        foreach (var host in new[] { "localhost", "127.0.0.1", "wanetra.example", "192.168.1.10" })
        {
            using var client = factory.CreateClient();
            client.DefaultRequestHeaders.Host = host;

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/status")).StatusCode);
        }
    }
}

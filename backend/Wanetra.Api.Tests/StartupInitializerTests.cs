using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Application.Startup;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests;

public class StartupInitializerTests(WanetraApiFactory factory) : IClassFixture<WanetraApiFactory>
{
    [Fact]
    public async Task Running_the_initializer_twice_keeps_one_alert_rule_and_the_default_targets()
    {
        int targetsBefore;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            targetsBefore = await db.ProbeTargets.CountAsync();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var initializer = scope.ServiceProvider.GetRequiredService<StartupInitializer>();
            await initializer.InitializeAsync(CancellationToken.None);
            await initializer.InitializeAsync(CancellationToken.None);
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var readDb = readScope.ServiceProvider.GetRequiredService<WanetraDbContext>();
        Assert.Single(await readDb.AlertRules.ToListAsync());
        Assert.Equal(targetsBefore, await readDb.ProbeTargets.CountAsync());
    }
}

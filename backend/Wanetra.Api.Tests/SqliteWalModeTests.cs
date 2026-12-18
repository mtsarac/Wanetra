using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Infrastructure;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests;

public class SqliteWalModeTests
{
    [Fact]
    public async Task Opens_connections_in_wal_journal_mode()
    {
        var dataPath = Directory.CreateTempSubdirectory("wanetra-wal-tests-").FullName;
        try
        {
            var services = new ServiceCollection();
            services.AddInfrastructure(dataPath);
            await using var provider = services.BuildServiceProvider();

            using var scope = provider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            var connection = dbContext.Database.GetDbConnection();
            await dbContext.Database.OpenConnectionAsync();

            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("wal", (await command.ExecuteScalarAsync())?.ToString());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }
}

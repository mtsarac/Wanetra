using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Wanetra.Infrastructure.Notifications;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wanetra.Api.Secrets;
using Wanetra.Application.Notifications;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests.Notifications;

public class NotificationSecretKeyLossTests
{
    [Fact]
    public async Task Restart_without_the_key_ring_keeps_stored_ciphertext_identical()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var keysPath = Path.Combine(dataPath, "keys");
        try
        {
            string ciphertext;
            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(
                    NewConfiguration("""{"serverUrl":"https://ntfy.sh","topic":"t","password":"private-password"}"""));
                await db.SaveChangesAsync();

                await provider.MigrateNotificationSecretsAsync();

                ciphertext = (await db.NotificationConfigurations.AsNoTracking().SingleAsync()).ConfigurationJson;
                Assert.DoesNotContain("private-password", ciphertext);
            }

            Directory.Delete(keysPath, recursive: true);

            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                var stored = await db.NotificationConfigurations.AsNoTracking().SingleAsync();
                Assert.Equal(ciphertext, stored.ConfigurationJson);

                var configuration = Assert.Single(await scope.ServiceProvider
                    .GetRequiredService<INotificationConfigurationRepository>()
                    .ListAsync(CancellationToken.None));
                Assert.True(configuration.SecretsUnreadable);
                Assert.Equal(ciphertext, configuration.ConfigurationJson);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Saving_an_unrelated_setting_with_a_replaced_key_ring_keeps_stored_ciphertext()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            string ciphertext;
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"t","password":"private-password"}"""));
                await db.SaveChangesAsync();

                await provider.MigrateNotificationSecretsAsync();

                ciphertext = (await db.NotificationConfigurations.AsNoTracking().SingleAsync()).ConfigurationJson;
                Assert.DoesNotContain("private-password", ciphertext);
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                var stored = Assert.Single(await service.ListAsync(CancellationToken.None));
                Assert.True(stored.SecretsUnreadable);
                await service.SaveAsync(
                [
                    (stored.Provider, stored.Enabled, """{"serverUrl":"https://ntfy.sh","topic":"t","password":""}"""),
                    ("webhook", true, """{"url":"https://example.com/hook","headers":{"X-Token":"hook-secret"}}""")
                ], CancellationToken.None);

                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                var row = await db.NotificationConfigurations.AsNoTracking()
                    .SingleAsync(configuration => configuration.Provider == "ntfy");
                Assert.Equal(ciphertext, row.ConfigurationJson);
            }

            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var restored = (await scope.ServiceProvider
                    .GetRequiredService<INotificationConfigurationRepository>()
                    .ListAsync(CancellationToken.None))
                    .Single(configuration => configuration.Provider == "ntfy");
                using var document = JsonDocument.Parse(restored.ConfigurationJson);
                Assert.Equal("private-password", document.RootElement.GetProperty("password").GetString());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Restoring_the_original_key_ring_makes_secrets_readable_again_without_a_save()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"t","password":"private-password"}"""));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<INotificationConfigurationRepository>();
                var configuration = Assert.Single(await repository.ListAsync(CancellationToken.None));
                Assert.True(configuration.SecretsUnreadable);
            }

            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<INotificationConfigurationRepository>();
                var configuration = Assert.Single(await repository.ListAsync(CancellationToken.None));
                Assert.False(configuration.SecretsUnreadable);
                using var document = JsonDocument.Parse(configuration.ConfigurationJson);
                Assert.Equal("private-password", document.RootElement.GetProperty("password").GetString());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task A_new_secret_looking_like_the_protected_prefix_is_stored_encrypted_next_to_unreadable_secrets()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            string ciphertext;
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"t","password":"private-password"}"""));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
                ciphertext = (await db.NotificationConfigurations.AsNoTracking().SingleAsync()).ConfigurationJson;
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                await service.SaveAsync(
                [
                    ("ntfy", true, """{"serverUrl":"https://ntfy.sh","topic":"t","password":"","token":"enc:v1:looks-protected"}""")
                ], CancellationToken.None);

                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                var row = await db.NotificationConfigurations.AsNoTracking().SingleAsync();
                using var document = JsonDocument.Parse(row.ConfigurationJson);
                var storedToken = document.RootElement.GetProperty("token").GetString();
                Assert.NotEqual("enc:v1:looks-protected", storedToken);
                Assert.Equal(
                    "enc:v1:looks-protected",
                    scope.ServiceProvider.GetRequiredService<ISecretProtector>().Unprotect(storedToken!));
                using var originalDocument = JsonDocument.Parse(ciphertext);
                Assert.Equal(
                    originalDocument.RootElement.GetProperty("password").GetString(),
                    document.RootElement.GetProperty("password").GetString());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Migration_with_a_replaced_key_ring_keeps_the_old_ciphertext_decryptable()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            string tokenCiphertext;
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                tokenCiphertext = scope.ServiceProvider.GetRequiredService<ISecretProtector>().Protect("private-token");
                db.NotificationConfigurations.Add(NewConfiguration(
                    $$"""{"serverUrl":"https://ntfy.sh","topic":"t","password":"plain-password","token":"{{tokenCiphertext}}"}"""));
                await db.SaveChangesAsync();
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                var stored = await db.NotificationConfigurations.AsNoTracking().SingleAsync();
                using var document = JsonDocument.Parse(stored.ConfigurationJson);
                var rewrappedToken = document.RootElement.GetProperty("token").GetString();
                Assert.NotEqual(tokenCiphertext, rewrappedToken);
                Assert.Equal(
                    tokenCiphertext,
                    scope.ServiceProvider.GetRequiredService<ISecretProtector>().Unprotect(rewrappedToken!));
                Assert.NotEqual("plain-password", document.RootElement.GetProperty("password").GetString());
                Assert.True(stored.SecretsEncrypted);
            }

            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                Assert.Equal(
                    "private-token",
                    provider.GetRequiredService<ISecretProtector>().Unprotect(tokenCiphertext));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Migration_encrypts_every_webhook_header_value()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var keysPath = Path.Combine(dataPath, "keys");
        try
        {
            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"url":"https://example.com","headers":{"X-Token":"first","x-token":"second","Authorization":"third"}}""",
                    "webhook"));
                await db.SaveChangesAsync();

                await provider.MigrateNotificationSecretsAsync();

                var stored = await db.NotificationConfigurations.AsNoTracking().SingleAsync();
                Assert.DoesNotContain("\"first\"", stored.ConfigurationJson);
                Assert.DoesNotContain("\"second\"", stored.ConfigurationJson);
                Assert.DoesNotContain("\"third\"", stored.ConfigurationJson);

                var configuration = Assert.Single(await scope.ServiceProvider
                    .GetRequiredService<INotificationConfigurationRepository>()
                    .ListAsync(CancellationToken.None));
                using var document = JsonDocument.Parse(configuration.ConfigurationJson);
                var headers = document.RootElement.GetProperty("headers");
                Assert.Equal("first", headers.GetProperty("X-Token").GetString());
                Assert.Equal("second", headers.GetProperty("x-token").GetString());
                Assert.Equal("third", headers.GetProperty("Authorization").GetString());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    private static NotificationConfiguration NewConfiguration(string configurationJson, string provider = "ntfy") => new()
    {
        Provider = provider,
        Enabled = true,
        ConfigurationJson = configurationJson,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow,
    };

    private static ServiceProvider BuildProvider(string databasePath, string keysPath)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<WanetraDbContext>(options => options.UseSqlite($"Data Source={databasePath}"));
        services.AddScoped<INotificationConfigurationRepository, NotificationConfigurationRepository>();
        services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
            .SetApplicationName("Wanetra.Tests");
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddSingleton<NotificationSecretProtector>();
        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient<NtfyNotificationProvider>();
        services.AddHttpClient<WebhookNotificationProvider>();
        services.AddScoped<INotificationProvider>(provider => provider.GetRequiredService<NtfyNotificationProvider>());
        services.AddScoped<INotificationProvider>(provider => provider.GetRequiredService<WebhookNotificationProvider>());
        services.AddScoped<NotificationConfigurationService>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Saving_with_unreadable_secrets_preserves_case_distinct_webhook_headers_by_exact_path()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"url":"https://example.com/hook","headers":{"X-Fixture":"fixture-a","x-fixture":"fixture-b"}}""",
                    "webhook"));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                var saved = await service.SaveAsync(
                [
                    ("webhook", true, """{"url":"https://example.com/hook"}""")
                ], CancellationToken.None);
                Assert.True(Assert.Single(saved).SecretsUnreadable);
            }

            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var configuration = Assert.Single(await scope.ServiceProvider
                    .GetRequiredService<INotificationConfigurationRepository>()
                    .ListAsync(CancellationToken.None));
                Assert.False(configuration.SecretsUnreadable);
                using var document = JsonDocument.Parse(configuration.ConfigurationJson);
                var headers = document.RootElement.GetProperty("headers");
                Assert.Equal("fixture-a", headers.GetProperty("X-Fixture").GetString());
                Assert.Equal("fixture-b", headers.GetProperty("x-fixture").GetString());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Saving_a_value_equal_to_readable_stored_ciphertext_encrypts_it()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var keysPath = Path.Combine(dataPath, "keys");
        try
        {
            string storedCiphertext;
            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"url":"https://example.com/hook","headers":{"X-Token":"original-secret"}}""",
                    "webhook"));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
                storedCiphertext = (await db.NotificationConfigurations.AsNoTracking().SingleAsync())
                    .ConfigurationJson;
            }

            string headerCiphertext;
            using (var document = JsonDocument.Parse(storedCiphertext))
            {
                headerCiphertext = document.RootElement.GetProperty("headers").GetProperty("X-Token").GetString()!;
            }

            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                var saved = await service.SaveAsync(
                [
                    ("webhook", true, "{\"url\":\"https://example.com/hook\",\"headers\":{\"X-Token\":\"" + headerCiphertext + "\"}}")
                ], CancellationToken.None);
                Assert.False(Assert.Single(saved).SecretsUnreadable);
            }

            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
                var row = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
                    .NotificationConfigurations.AsNoTracking().SingleAsync();
                using var document = JsonDocument.Parse(row.ConfigurationJson);
                var stored = document.RootElement.GetProperty("headers").GetProperty("X-Token").GetString();
                Assert.NotEqual(headerCiphertext, stored);
                Assert.Equal(headerCiphertext, protector.Unprotect(stored!));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Replacing_every_unreadable_secret_clears_SecretsUnreadable_without_prefix_matching()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"t","password":"old-password"}"""));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                var saved = await service.SaveAsync(
                [
                    ("ntfy", true, """{"serverUrl":"https://ntfy.sh","topic":"t","password":"new-password","token":"enc:v1:looks-protected"}""")
                ], CancellationToken.None);
                var configuration = Assert.Single(saved);
                Assert.False(configuration.SecretsUnreadable);

                var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
                var row = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
                    .NotificationConfigurations.AsNoTracking().SingleAsync();
                using var document = JsonDocument.Parse(row.ConfigurationJson);
                Assert.Equal("new-password", protector.Unprotect(document.RootElement.GetProperty("password").GetString()!));
                Assert.Equal(
                    "enc:v1:looks-protected",
                    protector.Unprotect(document.RootElement.GetProperty("token").GetString()!));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Saving_with_unreadable_secrets_preserves_duplicate_leaf_keys_across_case_distinct_headers_objects()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"url":"https://example.com/hook","headers":{"X-Token":"first-secret"},"Headers":{"X-Token":"second-secret"}}""",
                    "webhook"));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                await service.SaveAsync(
                [
                    ("webhook", true, """{"url":"https://example.com/hook"}""")
                ], CancellationToken.None);
            }

            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var configuration = Assert.Single(await scope.ServiceProvider
                    .GetRequiredService<INotificationConfigurationRepository>()
                    .ListAsync(CancellationToken.None));
                Assert.False(configuration.SecretsUnreadable);
                using var document = JsonDocument.Parse(configuration.ConfigurationJson);
                Assert.Equal("first-secret", document.RootElement.GetProperty("headers").GetProperty("X-Token").GetString());
                Assert.Equal("second-secret", document.RootElement.GetProperty("Headers").GetProperty("X-Token").GetString());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Saving_an_explicit_value_equal_to_unreadable_ciphertext_encrypts_it()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            string ciphertext;
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"t","password":"private-password"}"""));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
                ciphertext = (await db.NotificationConfigurations.AsNoTracking().SingleAsync()).ConfigurationJson;
            }

            string passwordCiphertext;
            using (var document = JsonDocument.Parse(ciphertext))
            {
                passwordCiphertext = document.RootElement.GetProperty("password").GetString()!;
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                var saved = await service.SaveAsync(
                [
                    ("ntfy", true, "{\"serverUrl\":\"https://ntfy.sh\",\"topic\":\"t\",\"password\":\"" + passwordCiphertext + "\"}")
                ], CancellationToken.None);
                Assert.False(Assert.Single(saved).SecretsUnreadable);

                var row = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
                    .NotificationConfigurations.AsNoTracking().SingleAsync();
                using var document = JsonDocument.Parse(row.ConfigurationJson);
                var stored = document.RootElement.GetProperty("password").GetString();
                Assert.NotEqual(passwordCiphertext, stored);
                Assert.Equal(
                    passwordCiphertext,
                    scope.ServiceProvider.GetRequiredService<ISecretProtector>().Unprotect(stored!));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Replacing_the_last_unreadable_secret_clears_SecretsUnreadable_even_with_a_retained_blank_token()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"t","password":"private-password","token":""}"""));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                var saved = await service.SaveAsync(
                [
                    ("ntfy", true, """{"serverUrl":"https://ntfy.sh","topic":"t","password":"new-password","token":""}""")
                ], CancellationToken.None);
                var configuration = Assert.Single(saved);
                Assert.False(configuration.SecretsUnreadable);

                var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
                var row = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
                    .NotificationConfigurations.AsNoTracking().SingleAsync();
                using var document = JsonDocument.Parse(row.ConfigurationJson);
                Assert.Equal("new-password", protector.Unprotect(document.RootElement.GetProperty("password").GetString()!));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task A_normal_save_with_a_readable_key_ring_keeps_stored_ciphertext_unchanged()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var keysPath = Path.Combine(dataPath, "keys");
        try
        {
            string ciphertext;
            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"private-password"}"""));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
                ciphertext = (await db.NotificationConfigurations.AsNoTracking().SingleAsync()).ConfigurationJson;
            }

            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                await service.SaveAsync(
                [
                    ("ntfy", true, """{"serverUrl":"https://ntfy.sh","topic":"wanetra","priority":"high","password":""}""")
                ], CancellationToken.None);

                var row = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
                    .NotificationConfigurations.AsNoTracking().SingleAsync();
                using var document = JsonDocument.Parse(row.ConfigurationJson);
                Assert.Equal(
                    JsonDocument.Parse(ciphertext).RootElement.GetProperty("password").GetString(),
                    document.RootElement.GetProperty("password").GetString());
                Assert.DoesNotContain("private-password", row.ConfigurationJson);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Saving_with_mixed_keys_agrees_between_the_save_response_and_a_fresh_read()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var originalKeys = Path.Combine(dataPath, "keys-original");
        var replacedKeys = Path.Combine(dataPath, "keys-replaced");
        try
        {
            using (var provider = BuildProvider(databasePath, originalKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"serverUrl":"https://ntfy.sh","topic":"t","password":"old-password"}"""));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await provider.MigrateNotificationSecretsAsync();
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                await service.SaveAsync(
                [
                    ("ntfy", true, """{"serverUrl":"https://ntfy.sh","topic":"t","password":"","token":"mixed-token"}""")
                ], CancellationToken.None);
            }

            using (var provider = BuildProvider(databasePath, replacedKeys))
            {
                await using var scope = provider.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>();
                var saved = await service.SaveAsync(
                [
                    ("ntfy", true, """{"serverUrl":"https://ntfy.sh","topic":"t","password":"new-password","token":""}""")
                ], CancellationToken.None);
                var fresh = Assert.Single(await scope.ServiceProvider
                    .GetRequiredService<INotificationConfigurationRepository>()
                    .ListAsync(CancellationToken.None));

                Assert.Equal(fresh.SecretsUnreadable, Assert.Single(saved).SecretsUnreadable);
                Assert.False(fresh.SecretsUnreadable);
                using var document = JsonDocument.Parse(fresh.ConfigurationJson);
                Assert.Equal("new-password", document.RootElement.GetProperty("password").GetString());
                Assert.Equal("mixed-token", document.RootElement.GetProperty("token").GetString());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task A_blank_headers_save_keeps_the_headers_the_webhook_actually_sends()
    {
        var dataPath = NewTempPath();
        Directory.CreateDirectory(dataPath);
        var databasePath = Path.Combine(dataPath, "wanetra.db");
        var keysPath = Path.Combine(dataPath, "keys");
        try
        {
            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                await db.Database.MigrateAsync();
                db.NotificationConfigurations.Add(NewConfiguration(
                    """{"url":"https://example.com/hook","Headers":{"X-Token":"stored-a"},"headers":{"X-Token":"stored-b"}}""",
                    "webhook"));
                await db.SaveChangesAsync();
                await provider.MigrateNotificationSecretsAsync();
            }

            using (var provider = BuildProvider(databasePath, keysPath))
            {
                await using var scope = provider.CreateAsyncScope();
                var repository = scope.ServiceProvider
                    .GetRequiredService<INotificationConfigurationRepository>();
                var before = Assert.Single(await repository.ListAsync(CancellationToken.None));
                Assert.Equal("stored-b", SendAndReadHeader(before.ConfigurationJson));

                await scope.ServiceProvider.GetRequiredService<NotificationConfigurationService>()
                    .SaveAsync(
                    [
                        ("webhook", true, """{"url":"https://example.com/hook","headers":""}""")
                    ], CancellationToken.None);

                var after = Assert.Single(await repository.ListAsync(CancellationToken.None));
                Assert.Equal("stored-b", SendAndReadHeader(after.ConfigurationJson));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    private static string SendAndReadHeader(string configurationJson)
    {
        var handler = new RecordingHttpHandler();
        var webhook = new WebhookNotificationProvider(
            new HttpClient(handler),
            NullLogger<WebhookNotificationProvider>.Instance);
        webhook.SendAsync(NotificationMessageBuilder.Test("webhook"), configurationJson, CancellationToken.None)
            .GetAwaiter().GetResult();
        return handler.Requests.Single().Headers.GetValues("X-Token").Single();
    }

    private sealed class RecordingHttpHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static string NewTempPath() =>
        Path.Combine(Path.GetTempPath(), $"wanetra-keyloss-tests-{Guid.NewGuid():N}");
}

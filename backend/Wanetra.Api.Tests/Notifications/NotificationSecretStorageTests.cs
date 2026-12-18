using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Api.Contracts;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests.Notifications;

public class NotificationSecretStorageTests
{
    [Fact]
    public async Task Ntfy_credentials_are_encrypted_at_rest_and_still_readable_through_the_repository()
    {
        await using var factory = new WanetraApiFactory();
        var client = factory.CreateApiClient();
        var response = await client.PutAsJsonAsync("/api/notifications", new NotificationConfigurationUpdateListRequest(
            [new NotificationConfigurationUpdateRequest(
                "ntfy",
                true,
                """{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"private-password","token":"private-token"}""")]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            var stored = await db.NotificationConfigurations.SingleAsync(configuration => configuration.Provider == "ntfy");
            Assert.DoesNotContain("private-password", stored.ConfigurationJson);
            Assert.DoesNotContain("private-token", stored.ConfigurationJson);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var configuration = (await scope.ServiceProvider
                .GetRequiredService<INotificationConfigurationRepository>()
                .ListAsync(CancellationToken.None)).Single();
            using var document = JsonDocument.Parse(configuration.ConfigurationJson);
            Assert.Equal("private-password", document.RootElement.GetProperty("password").GetString());
            Assert.Equal("private-token", document.RootElement.GetProperty("token").GetString());
        }

        var list = await client.GetFromJsonAsync<NotificationConfigurationListResponse>("/api/notifications");
        var ntfy = Assert.Single(list!.Configurations);
        Assert.Equal("https://ntfy.sh", ntfy.ServerUrl);
        Assert.True(ntfy.HasCredentials);
    }

    [Fact]
    public async Task Webhook_header_values_are_encrypted_at_rest()
    {
        await using var factory = new WanetraApiFactory();
        var client = factory.CreateApiClient();
        var response = await client.PutAsJsonAsync("/api/notifications", new NotificationConfigurationUpdateListRequest(
            [new NotificationConfigurationUpdateRequest(
                "webhook",
                true,
                """{"url":"https://example.com/hook","method":"POST","headers":{"Authorization":"Bearer private-header"}}""")]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
        var stored = await db.NotificationConfigurations.SingleAsync(configuration => configuration.Provider == "webhook");
        Assert.DoesNotContain("Bearer private-header", stored.ConfigurationJson);
    }

    [Fact]
    public async Task Unreadable_secrets_are_surfaced_kept_on_unrelated_save_and_replaced_explicitly()
    {
        const string ciphertext = "enc:v1:not-a-valid-payload";
        await using var factory = new WanetraApiFactory();
        var client = factory.CreateApiClient();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            db.NotificationConfigurations.Add(new NotificationConfiguration
            {
                Provider = "ntfy",
                Enabled = true,
                SecretsEncrypted = true,
                ConfigurationJson =
                    $$"""{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"{{ciphertext}}"}""",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var unreadable = await client.GetFromJsonAsync<NotificationConfigurationListResponse>("/api/notifications");
        Assert.True(Assert.Single(unreadable!.Configurations).SecretsUnreadable);

        var list = await client.GetFromJsonAsync<NotificationConfigurationListResponse>("/api/notifications");
        var ntfy = Assert.Single(list!.Configurations);
        Assert.Equal("https://ntfy.sh", ntfy.ServerUrl);
        Assert.True(ntfy.HasCredentials);
        Assert.True(ntfy.SecretsUnreadable);

        var test = await client.PostAsJsonAsync(
            "/api/notifications/test",
            new NotificationTestRequest(ntfy.Id, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, test.StatusCode);
        Assert.Equal("secrets_unreadable", (await test.Content.ReadFromJsonAsync<ApiError>())!.Code);

        var unrelated = await client.PutAsJsonAsync("/api/notifications", new NotificationConfigurationUpdateListRequest(
            [new NotificationConfigurationUpdateRequest("ntfy", true, """{"serverUrl":"","topic":"","priority":"high"}""")]));
        Assert.Equal(HttpStatusCode.OK, unrelated.StatusCode);
        Assert.True(Assert.Single((await unrelated.Content.ReadFromJsonAsync<NotificationConfigurationListResponse>())!.Configurations).SecretsUnreadable);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            var stored = await db.NotificationConfigurations.AsNoTracking().SingleAsync();
            Assert.True(stored.SecretsEncrypted);
            Assert.DoesNotContain(ciphertext, stored.ConfigurationJson);
        }
        var stillUnreadable = await client.GetFromJsonAsync<NotificationConfigurationListResponse>("/api/notifications");
        Assert.True(Assert.Single(stillUnreadable!.Configurations).SecretsUnreadable);

        var replacement = await client.PutAsJsonAsync("/api/notifications", new NotificationConfigurationUpdateListRequest(
            [new NotificationConfigurationUpdateRequest("ntfy", true, """{"serverUrl":"","topic":"","password":"new-password"}""")]));
        Assert.Equal(HttpStatusCode.OK, replacement.StatusCode);
        Assert.False(Assert.Single((await replacement.Content.ReadFromJsonAsync<NotificationConfigurationListResponse>())!.Configurations).SecretsUnreadable);

        using (var scope = factory.Services.CreateScope())
        {
            var stored = await scope.ServiceProvider
                .GetRequiredService<INotificationConfigurationRepository>()
                .ListAsync(CancellationToken.None);
            var configuration = Assert.Single(stored);
            Assert.False(configuration.SecretsUnreadable);
            using var document = JsonDocument.Parse(configuration.ConfigurationJson);
            Assert.Equal("new-password", document.RootElement.GetProperty("password").GetString());
        }
    }

    [Fact]
    public async Task A_user_secret_that_starts_with_the_protected_prefix_is_stored_encrypted_and_round_trips()
    {
        await using var factory = new WanetraApiFactory();
        var client = factory.CreateApiClient();
        const string userSecret = "enc:v1:user-secret";
        var response = await client.PutAsJsonAsync("/api/notifications", new NotificationConfigurationUpdateListRequest(
            [new NotificationConfigurationUpdateRequest(
                "ntfy",
                true,
                $$"""{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"{{userSecret}}"}""")]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = factory.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
            .NotificationConfigurations.AsNoTracking().SingleAsync();
        Assert.True(stored.SecretsEncrypted);
        Assert.DoesNotContain(userSecret, stored.ConfigurationJson);

        var configuration = Assert.Single(await scope.ServiceProvider
            .GetRequiredService<INotificationConfigurationRepository>()
            .ListAsync(CancellationToken.None));
        Assert.False(configuration.SecretsUnreadable);
        using var document = JsonDocument.Parse(configuration.ConfigurationJson);
        Assert.Equal(userSecret, document.RootElement.GetProperty("password").GetString());
    }

    [Theory]
    [InlineData("""{"serverUrl":"https://ntfy.sh","topic":"t","password":"first","password":"second"}""")]
    [InlineData("""{"url":"https://example.com/hook","headers":{"Authorization":"first","Authorization":"second"}}""")]
    public async Task Duplicate_json_property_names_are_rejected_with_a_clean_400(string configurationJson)
    {
        await using var factory = new WanetraApiFactory();
        var client = factory.CreateApiClient();
        var provider = configurationJson.Contains("serverUrl") ? "ntfy" : "webhook";

        var response = await client.PutAsJsonAsync("/api/notifications", new NotificationConfigurationUpdateListRequest(
            [new NotificationConfigurationUpdateRequest(provider, true, configurationJson)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
        using var scope = factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
            .NotificationConfigurations.AnyAsync());
    }
}

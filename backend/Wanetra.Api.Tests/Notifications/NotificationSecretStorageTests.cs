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
                ConfigurationJson =
                    $$"""{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"{{ciphertext}}"}""",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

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
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            var stored = await db.NotificationConfigurations.AsNoTracking().SingleAsync();
            Assert.Contains(ciphertext, stored.ConfigurationJson);
        }

        var replacement = await client.PutAsJsonAsync("/api/notifications", new NotificationConfigurationUpdateListRequest(
            [new NotificationConfigurationUpdateRequest("ntfy", true, """{"serverUrl":"","topic":"","password":"new-password"}""")]));
        Assert.Equal(HttpStatusCode.OK, replacement.StatusCode);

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
}

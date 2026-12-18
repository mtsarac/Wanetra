using System.Text;
using System.Text.Json;
using Wanetra.Application.Notifications;

namespace Wanetra.Api.Tests.Notifications;

public class NotificationSecretProtectionTests
{
    private const string Marker = "enc:";

    private sealed class MarkerProtector : ISecretProtector
    {
        private static bool IsProtected(string value) => value.StartsWith(Marker, StringComparison.Ordinal);

        public string Protect(string plaintext) => Marker + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext));

        public string Unprotect(string protectedValue)
        {
            if (!IsProtected(protectedValue))
            {
                return protectedValue;
            }

            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(protectedValue[Marker.Length..]));
            }
            catch (FormatException exception)
            {
                throw new InvalidOperationException("Invalid protected value.", exception);
            }
        }
    }

    private static NotificationSecretProtector CreateProtector() => new(new MarkerProtector());

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void Protect_encrypts_ntfy_password_and_token_but_leaves_public_fields()
    {
        var protector = CreateProtector();

        var protectedJson = protector.Protect(
            "ntfy",
            """{"serverUrl":"https://ntfy.sh","topic":"wanetra","username":"user","password":"private-password","token":"private-token","priority":"high","tags":["warning"]}""");

        var root = Parse(protectedJson);
        Assert.Equal("https://ntfy.sh", root.GetProperty("serverUrl").GetString());
        Assert.Equal("wanetra", root.GetProperty("topic").GetString());
        Assert.Equal("user", root.GetProperty("username").GetString());
        Assert.Equal("high", root.GetProperty("priority").GetString());
        Assert.StartsWith(Marker, root.GetProperty("password").GetString());
        Assert.StartsWith(Marker, root.GetProperty("token").GetString());
        Assert.DoesNotContain("private-password", protectedJson);
        Assert.DoesNotContain("private-token", protectedJson);
    }

    [Fact]
    public void Protect_encrypts_a_value_that_already_looks_protected()
    {
        var protector = CreateProtector();

        var protectedJson = protector.Protect("ntfy", """{"password":"enc:not-valid"}""");

        var root = Parse(protectedJson);
        Assert.StartsWith(Marker, root.GetProperty("password").GetString());
        Assert.DoesNotContain("enc:not-valid", protectedJson);
        var roundTripped = Parse(protector.Unprotect("ntfy", protectedJson));
        Assert.Equal("enc:not-valid", roundTripped.GetProperty("password").GetString());
    }

    [Fact]
    public void Protect_encrypts_webhook_header_values_but_leaves_names_and_url()
    {
        var protector = CreateProtector();

        var protectedJson = protector.Protect(
            "webhook",
            """{"url":"https://example.com/hook","method":"POST","headers":{"Authorization":"Bearer private","X-Trace":"trace"}}""");

        var root = Parse(protectedJson);
        Assert.Equal("https://example.com/hook", root.GetProperty("url").GetString());
        Assert.Equal("POST", root.GetProperty("method").GetString());
        var headers = root.GetProperty("headers");
        Assert.True(headers.TryGetProperty("Authorization", out var authorization));
        Assert.True(headers.TryGetProperty("X-Trace", out var trace));
        Assert.StartsWith(Marker, authorization.GetString());
        Assert.StartsWith(Marker, trace.GetString());
        Assert.DoesNotContain("Bearer private", protectedJson);
    }

    [Fact]
    public void Unprotect_strips_repeated_layers_from_repeated_protection()
    {
        var protector = CreateProtector();
        const string json = """{"serverUrl":"https://ntfy.sh","topic":"t","password":"secret"}""";

        var twice = protector.Protect("ntfy", protector.Protect("ntfy", json));

        Assert.Equal(json, protector.Unprotect("ntfy", protector.Unprotect("ntfy", twice)));
    }

    [Fact]
    public void Unprotect_restores_the_plain_secret_values()
    {
        var protector = CreateProtector();
        const string json = """{"serverUrl":"https://ntfy.sh","topic":"t","password":"private-password","token":"private-token"}""";

        var roundTripped = protector.Unprotect("ntfy", protector.Protect("ntfy", json));

        var root = Parse(roundTripped);
        Assert.Equal("private-password", root.GetProperty("password").GetString());
        Assert.Equal("private-token", root.GetProperty("token").GetString());
    }

    [Fact]
    public void Unprotect_leaves_plain_values_alone()
    {
        var protector = CreateProtector();
        const string json = """{"url":"https://example.com","headers":{"X-Token":"not-encrypted"}}""";

        Assert.Equal(json, protector.Unprotect("webhook", json));
    }

    [Theory]
    [InlineData("ntfy", "not-json")]
    [InlineData("ntfy", "{}")]
    [InlineData("bogus", """{"password":"secret"}""")]
    [InlineData("webhook", """{"headers":"not-an-object"}""")]
    public void Protect_leaves_unrelated_or_invalid_json_unchanged(string provider, string json)
    {
        var protector = CreateProtector();

        Assert.Equal(json, protector.Protect(provider, json));
    }

    [Fact]
    public void Protect_matches_field_names_case_insensitively()
    {
        var protector = CreateProtector();

        var protectedJson = protector.Protect("ntfy", """{"Password":"private-password"}""");

        var root = Parse(protectedJson);
        Assert.StartsWith(Marker, root.GetProperty("Password").GetString());
    }

    [Fact]
    public void Protect_encrypts_every_case_insensitive_ntfy_match()
    {
        var protector = CreateProtector();

        var protectedJson = protector.Protect(
            "ntfy",
            """{"password":"first-password","Password":"second-password","token":"first-token","TOKEN":"second-token"}""");

        var root = Parse(protectedJson);
        Assert.StartsWith(Marker, root.GetProperty("password").GetString());
        Assert.StartsWith(Marker, root.GetProperty("Password").GetString());
        Assert.StartsWith(Marker, root.GetProperty("token").GetString());
        Assert.StartsWith(Marker, root.GetProperty("TOKEN").GetString());
        var roundTripped = Parse(protector.Unprotect("ntfy", protectedJson));
        Assert.Equal("first-password", roundTripped.GetProperty("password").GetString());
        Assert.Equal("second-password", roundTripped.GetProperty("Password").GetString());
        Assert.Equal("first-token", roundTripped.GetProperty("token").GetString());
        Assert.Equal("second-token", roundTripped.GetProperty("TOKEN").GetString());
    }

    [Fact]
    public void Protect_encrypts_webhook_headers_that_differ_only_by_case()
    {
        var protector = CreateProtector();

        var protectedJson = protector.Protect(
            "webhook",
            """{"url":"https://example.com/hook","headers":{"X-Token":"first","x-token":"second","Authorization":"third"}}""");

        var headers = Parse(protectedJson).GetProperty("headers");
        Assert.StartsWith(Marker, headers.GetProperty("X-Token").GetString());
        Assert.StartsWith(Marker, headers.GetProperty("x-token").GetString());
        Assert.StartsWith(Marker, headers.GetProperty("Authorization").GetString());
        var roundTripped = Parse(protector.Unprotect("webhook", protectedJson)).GetProperty("headers");
        Assert.Equal("first", roundTripped.GetProperty("X-Token").GetString());
        Assert.Equal("second", roundTripped.GetProperty("x-token").GetString());
        Assert.Equal("third", roundTripped.GetProperty("Authorization").GetString());
    }

    [Fact]
    public void Protect_encrypts_every_case_insensitive_headers_object()
    {
        var protector = CreateProtector();

        var protectedJson = protector.Protect(
            "webhook",
            """{"url":"https://example.com/hook","headers":{"Authorization":"first-secret"},"Headers":{"X-Token":"second-secret"}}""");

        var root = Parse(protectedJson);
        Assert.StartsWith(Marker, root.GetProperty("headers").GetProperty("Authorization").GetString());
        Assert.StartsWith(Marker, root.GetProperty("Headers").GetProperty("X-Token").GetString());
        Assert.DoesNotContain("first-secret", protectedJson);
        Assert.DoesNotContain("second-secret", protectedJson);
        var roundTripped = Parse(protector.Unprotect("webhook", protectedJson));
        Assert.Equal("first-secret", roundTripped.GetProperty("headers").GetProperty("Authorization").GetString());
        Assert.Equal("second-secret", roundTripped.GetProperty("Headers").GetProperty("X-Token").GetString());
    }

    [Fact]
    public void HasProtectedValue_flags_ciphertext_residue_only_in_secret_fields()
    {
        var protector = CreateProtector();

        Assert.True(protector.HasProtectedValue("ntfy", """{"password":"enc:v1:not-valid"}"""));
        Assert.False(protector.HasProtectedValue("ntfy", """{"serverUrl":"https://example.com/enc:v1:not-valid"}"""));
        Assert.True(protector.HasProtectedValue("webhook", """{"url":"https://example.com","headers":{"X-Token":"enc:v1:x"}}"""));
        Assert.False(protector.HasProtectedValue("webhook", """{"url":"https://example.com/enc:v1:x","headers":{"X-Trace":"1"}}"""));
    }
}

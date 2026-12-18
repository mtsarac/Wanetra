using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Wanetra.Application.Notifications;

namespace Wanetra.Api.Secrets;

public sealed class DataProtectionSecretProtector : ISecretProtector
{
    private const string Prefix = "enc:v1:";
    private const string Purpose = "Wanetra.NotificationSecrets.v1";
    private readonly IDataProtector protector;

    public DataProtectionSecretProtector(IDataProtectionProvider provider)
    {
        protector = provider.CreateProtector(Purpose);
    }

    public bool IsProtected(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

    public string Protect(string plaintext) =>
        Prefix + protector.Protect(plaintext);

    public string Unprotect(string protectedValue)
    {
        if (!IsProtected(protectedValue))
        {
            return protectedValue;
        }

        try
        {
            return protector.Unprotect(protectedValue[Prefix.Length..]);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            throw new InvalidOperationException(
                "A stored notification secret could not be decrypted. The Data Protection key ring may be missing or was replaced.",
                exception);
        }
    }
}

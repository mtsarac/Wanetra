using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Wanetra.Application.Notifications;

namespace Wanetra.Api.Secrets;

public static class DataProtectionSetup
{
    public const string CertificatePathVariable = "WANETRA_DATA_PROTECTION_CERTIFICATE";
    public const string CertificatePasswordVariable = "WANETRA_DATA_PROTECTION_CERTIFICATE_PASSWORD";

    public static IServiceCollection AddWanetraDataProtection(
        this IServiceCollection services,
        IConfiguration configuration,
        string dataPath)
    {
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("Wanetra")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataPath, "keys")));

        var certificatePath = configuration[CertificatePathVariable];
        if (!string.IsNullOrWhiteSpace(certificatePath))
        {
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(
                certificatePath,
                configuration[CertificatePasswordVariable]);
            dataProtection.ProtectKeysWithCertificate(certificate);
        }

        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        return services;
    }
}

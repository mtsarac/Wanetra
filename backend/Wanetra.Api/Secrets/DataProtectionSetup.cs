using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Wanetra.Application.Notifications;

namespace Wanetra.Api.Secrets;

public static class DataProtectionSetup
{
    public const string CertificatePathVariable = "WANETRA_DATA_PROTECTION_CERTIFICATE";
    public const string CertificatePasswordVariable = "WANETRA_DATA_PROTECTION_CERTIFICATE_PASSWORD";
    public const string PreviousCertificatePathVariable = "WANETRA_DATA_PROTECTION_CERTIFICATE_PREVIOUS";
    public const string PreviousCertificatePasswordVariable = "WANETRA_DATA_PROTECTION_CERTIFICATE_PREVIOUS_PASSWORD";

    public static IServiceCollection AddWanetraDataProtection(
        this IServiceCollection services,
        IConfiguration configuration,
        string dataPath)
    {
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("Wanetra")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataPath, "keys")));

        var certificate = LoadCertificate(
            configuration,
            CertificatePathVariable,
            CertificatePasswordVariable);
        if (certificate is not null)
        {
            dataProtection.ProtectKeysWithCertificate(certificate);
            var previous = LoadCertificate(
                configuration,
                PreviousCertificatePathVariable,
                PreviousCertificatePasswordVariable);
            if (previous is not null)
            {
                dataProtection.UnprotectKeysWithAnyCertificate(certificate, previous);
            }
        }

        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        return services;
    }

    private static X509Certificate2? LoadCertificate(
        IConfiguration configuration,
        string pathVariable,
        string passwordVariable)
    {
        var path = configuration[pathVariable];
        return string.IsNullOrWhiteSpace(path)
            ? null
            : X509CertificateLoader.LoadPkcs12FromFile(path, configuration[passwordVariable]);
    }
}

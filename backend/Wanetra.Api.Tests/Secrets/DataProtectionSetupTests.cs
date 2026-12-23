using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Api.Secrets;
using Wanetra.Application.Notifications;

namespace Wanetra.Api.Tests.Secrets;

public class DataProtectionSetupTests
{
    [Fact]
    public void Keys_are_persisted_under_the_data_path_by_default()
    {
        var dataPath = NewTempPath();
        try
        {
            using var provider = BuildProvider(dataPath, configuration: null);
            var protector = provider.GetRequiredService<ISecretProtector>();

            var protectedValue = protector.Protect("secret-value");

            var keysPath = Path.Combine(dataPath, "keys");
            Assert.True(Directory.Exists(keysPath));
            Assert.NotEmpty(Directory.GetFiles(keysPath, "*.xml"));
            Assert.Equal("secret-value", protector.Unprotect(protectedValue));
        }
        finally
        {
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public void Secrets_survive_a_restart_with_the_same_data_path()
    {
        var dataPath = NewTempPath();
        try
        {
            string protectedValue;
            using (var provider = BuildProvider(dataPath, configuration: null))
            {
                protectedValue = provider.GetRequiredService<ISecretProtector>().Protect("secret-value");
            }

            using (var provider = BuildProvider(dataPath, configuration: null))
            {
                Assert.Equal("secret-value", provider.GetRequiredService<ISecretProtector>().Unprotect(protectedValue));
            }
        }
        finally
        {
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public void Certificate_from_the_environment_encrypts_the_key_ring()
    {
        var dataPath = NewTempPath();
        try
        {
            var certificatePath = Path.Combine(dataPath, "keys.pfx");
            const string password = "test-password";
            Directory.CreateDirectory(dataPath);
            CreateCertificate(certificatePath, password);

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [DataProtectionSetup.CertificatePathVariable] = certificatePath,
                    [DataProtectionSetup.CertificatePasswordVariable] = password,
                })
                .Build();

            string protectedValue;
            using (var provider = BuildProvider(dataPath, configuration))
            {
                protectedValue = provider.GetRequiredService<ISecretProtector>().Protect("secret-value");
            }

            var keyFile = Assert.Single(Directory.GetFiles(Path.Combine(dataPath, "keys"), "*.xml"));
            var keyXml = File.ReadAllText(keyFile);
            Assert.Contains("<EncryptedKey", keyXml);
            Assert.DoesNotContain("<value>", keyXml);

            using (var provider = BuildProvider(dataPath, configuration))
            {
                Assert.Equal("secret-value", provider.GetRequiredService<ISecretProtector>().Unprotect(protectedValue));
            }
        }
        finally
        {
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public void Previous_certificate_keeps_old_keys_readable_during_rotation()
    {
        var dataPath = NewTempPath();
        try
        {
            Directory.CreateDirectory(dataPath);
            var oldCertificatePath = Path.Combine(dataPath, "old.pfx");
            var newCertificatePath = Path.Combine(dataPath, "new.pfx");
            CreateCertificate(oldCertificatePath, "old-password");
            CreateCertificate(newCertificatePath, "new-password");

            var originalConfiguration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [DataProtectionSetup.CertificatePathVariable] = oldCertificatePath,
                    [DataProtectionSetup.CertificatePasswordVariable] = "old-password",
                })
                .Build();

            string protectedValue;
            using (var provider = BuildProvider(dataPath, originalConfiguration))
            {
                protectedValue = provider.GetRequiredService<ISecretProtector>().Protect("secret-value");
            }

            var rotatedConfiguration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [DataProtectionSetup.CertificatePathVariable] = newCertificatePath,
                    [DataProtectionSetup.CertificatePasswordVariable] = "new-password",
                    [DataProtectionSetup.PreviousCertificatePathVariable] = oldCertificatePath,
                    [DataProtectionSetup.PreviousCertificatePasswordVariable] = "old-password",
                })
                .Build();

            using (var provider = BuildProvider(dataPath, rotatedConfiguration))
            {
                Assert.Equal("secret-value", provider.GetRequiredService<ISecretProtector>().Unprotect(protectedValue));
            }
        }
        finally
        {
            Directory.Delete(dataPath, recursive: true);
        }
    }

    private static void CreateCertificate(string path, string password)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=wanetra-test",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyEncipherment, critical: false));
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
    }

    private static ServiceProvider BuildProvider(string dataPath, IConfiguration? configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWanetraDataProtection(configuration ?? new ConfigurationBuilder().Build(), dataPath);
        return services.BuildServiceProvider();
    }

    private static string NewTempPath() =>
        Path.Combine(Path.GetTempPath(), $"wanetra-dp-tests-{Guid.NewGuid():N}");
}

namespace Wanetra.Domain;

public class NotificationConfiguration
{
    public int Id { get; set; }
    public required string Provider { get; set; }
    public bool Enabled { get; set; }

    public string ConfigurationJson { get; set; } = "{}";

    public bool SecretsUnreadable { get; set; }

    public bool SecretsEncrypted { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public IReadOnlyList<string> RetainedSecretPaths { get; set; } = [];
}

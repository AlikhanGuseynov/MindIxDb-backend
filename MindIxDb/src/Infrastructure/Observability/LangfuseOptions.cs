namespace MindIxDb.Infrastructure.Observability;

public sealed class LangfuseOptions
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "https://cloud.langfuse.com";
    public string PublicKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public bool LogPayloads { get; set; }

    public bool HasCredentials()
    {
        return !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(SecretKey);
    }
}

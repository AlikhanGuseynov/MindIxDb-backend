using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace MindIxDb.Infrastructure.Observability;

public sealed class LangfuseTracing
{
    public const string ActivitySourceName = "MindIxDb.AI";
    private static readonly ActivitySource Source = new(ActivitySourceName);
    private readonly bool _effectiveLogPayloads;

    public LangfuseTracing(IOptions<LangfuseOptions> options, IWebHostEnvironment environment)
    {
        var config = options.Value ?? new LangfuseOptions();
        _effectiveLogPayloads = !environment.IsProduction() && config.LogPayloads;
    }

    public bool EffectiveLogPayloads => _effectiveLogPayloads;

    public Activity? StartChatMessageActivity()
    {
        return Source.StartActivity("chat.message", ActivityKind.Internal);
    }

    public Activity? StartLlmCallActivity()
    {
        return Source.StartActivity("llm.call", ActivityKind.Client);
    }

    public Activity? StartDiagnosticActivity(string name)
    {
        return Source.StartActivity(name, ActivityKind.Internal);
    }

    public string ComputeSha256(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
        var builder = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes)
        {
            builder.Append(b.ToString("x2"));
        }

        return builder.ToString();
    }
}

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace MindIxDb.Infrastructure.Observability;

public sealed class LangfuseTracing
{
    public const string ActivitySourceName = "MindIxDb.AI";
    private static readonly ActivitySource Source = new(ActivitySourceName);
    private static readonly AsyncLocal<int> StepCounter = new();
    private readonly bool _effectiveLogPayloads;

    public LangfuseTracing(IOptions<LangfuseOptions> options, IWebHostEnvironment environment)
    {
        var config = options.Value ?? new LangfuseOptions();
        _effectiveLogPayloads = !environment.IsProduction() && config.LogPayloads;
    }

    public bool EffectiveLogPayloads => _effectiveLogPayloads;

    public Activity? StartSessionActivity()
    {
        StepCounter.Value = 0;
        return Source.StartActivity("ai.session", ActivityKind.Internal);
    }

    public Activity? StartLlmCallActivity()
    {
        var step = ++StepCounter.Value;
        var activity = Source.StartActivity("llm.call", ActivityKind.Internal);
        activity?.SetTag("llm.step", step);
        return activity;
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

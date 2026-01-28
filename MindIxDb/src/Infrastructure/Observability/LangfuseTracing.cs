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
    private readonly IHashIdEncoder _hashIdEncoder;

    public LangfuseTracing(IOptions<LangfuseOptions> options, IWebHostEnvironment environment, IHashIdEncoder hashIdEncoder)
    {
        var config = options.Value ?? new LangfuseOptions();
        _effectiveLogPayloads = !environment.IsProduction() && config.LogPayloads;
        _hashIdEncoder = hashIdEncoder;
    }

    public bool EffectiveLogPayloads => _effectiveLogPayloads;

    public Activity? StartRootSessionActivity(
        string sessionId,
        long chatId,
        Guid userId,
        Guid? messageId = null)
    {
        StepCounter.Value = 0;

        // Clear any inherited Activity.Current from SignalR's AsyncLocal context.
        // Without this, OpenTelemetry SDK may use the existing activity as implicit parent,
        // causing multiple user messages to share a single trace.
        Activity.Current = null;

        var activity = Source.StartActivity("ai.session", ActivityKind.Server);
        if (activity == null)
        {
            return null;
        }

        var encodedChatId = _hashIdEncoder.Encode(chatId);
        var traceName = $"chat:{encodedChatId} msg:{messageId}";

        activity.SetTag("session.id", sessionId);
        activity.SetTag("chat.id", encodedChatId);
        activity.SetTag("user.id", userId.ToString());
        activity.SetTag("session.type", "chat");

        if (messageId.HasValue)
        {
            activity.SetTag("message.id", messageId.Value.ToString());
        }

        if (!string.IsNullOrWhiteSpace(traceName))
        {
            activity.DisplayName = traceName;
            activity.SetTag("trace.name", traceName);
            activity.SetTag("langfuse.trace.name", traceName);
        }

        activity.SetTag("langfuse.session.name", $"chat:{encodedChatId}");
        return activity;
    }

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

    /// <summary>
    /// Clears Activity.Current to prevent trace context leaking across SignalR hub invocations.
    /// Call this in a finally block after message processing completes.
    /// </summary>
    public static void ClearActivityContext()
    {
        Activity.Current = null;
    }
}

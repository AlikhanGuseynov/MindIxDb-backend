using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Tools.ProjectContext;

public class DetectIntentTool : IAgentTool
{
    private readonly ILogger<DetectIntentTool> _logger;

    public DetectIntentTool(ILogger<DetectIntentTool> logger)
    {
        _logger = logger;
    }

    public string Name => "detect_intent";
    public string Description => "Detects a high-level intent from the user message using simple keyword rules.";

    public AgentToolCategory Category => AgentToolCategory.ProjectContext;
    public IReadOnlyCollection<string> Tags => ["intent", "classification"];
    public IReadOnlyCollection<AgentStepType> AllowedStepTypes => [AgentStepType.DetectIntent];
    public string? InputDescription => "User message text and optional context metadata.";
    public string? OutputDescription => "Detected high-level intent label.";


    public Task<object?> ExecuteAsync(
        string arguments,
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("DetectIntentTool started. ChatId: {ChatId}", context.ChatId);

        var message = context.UserMessage?.ToLowerInvariant() ?? string.Empty;
        var intent = message.Contains("orders", StringComparison.Ordinal)
            || message.Contains("customers", StringComparison.Ordinal)
            || message.Contains("show", StringComparison.Ordinal)
            || message.Contains("list", StringComparison.Ordinal)
            || message.Contains("table", StringComparison.Ordinal)
            ? "sql_query"
            : "general";

        context.DetectedIntent = intent;
        context.Metadata["detected_intent"] = intent;
        context.Metadata["intent_source"] = "stub-keyword-detection";

        _logger.LogInformation("DetectIntentTool completed. Intent: {Intent}", intent);

        return Task.FromResult<object?>(new { intent });
    }
}

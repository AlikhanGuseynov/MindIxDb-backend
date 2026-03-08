using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core;

public class RuleBasedAgentPlanner
{
    private static readonly string[] SqlIntentKeywords =
    {
        "show",
        "list",
        "table",
        "orders",
        "customers"
    };

    private readonly ILogger<RuleBasedAgentPlanner> _logger;
    private readonly IAgentObservabilityService _observability;

    public RuleBasedAgentPlanner(
        IAgentObservabilityService observability,
        ILogger<RuleBasedAgentPlanner> logger)
    {
        _observability = observability;
        _logger = logger;
    }

    public Task<AgentExecutionPlan> BuildPlanAsync(
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogInformation("RuleBased planning started. RunId: {RunId}, ChatId: {ChatId}", context.RunId, context.ChatId);

        var strategy = DetectStrategy(context.UserMessage);
        var plan = strategy switch
        {
            "sql" => BuildSqlPlan(),
            _ => BuildSqlPlan()
        };

        _logger.LogInformation(
            "RuleBased planning finished. RunId: {RunId}, Strategy: {Strategy}, Steps: {StepCount}, PlanId: {PlanId}",
            context.RunId,
            strategy,
            plan.Steps.Count,
            plan.PlanId);

        context.Metadata["ruleBasedPlannerStrategy"] = strategy;
        context.Metadata["ruleBasedPlannerStepCount"] = plan.Steps.Count;
        _observability.RecordPlanBuilt(context, plan, "RuleBased");

        return Task.FromResult(plan);
    }

    private static string DetectStrategy(string? userMessage)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
            return "sql";

        var message = userMessage.ToLowerInvariant();
        return SqlIntentKeywords.Any(keyword => message.Contains(keyword, StringComparison.Ordinal))
            ? "sql"
            : "sql";
    }

    private static AgentExecutionPlan BuildSqlPlan()
    {
        return new AgentExecutionPlan
        {
            PlanId = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
            Steps =
            [
                CreateStep("s1", AgentStepType.DetectIntent, "detect_intent"),
                CreateStep("s2", AgentStepType.FindSchemaContext, "find_schema_context"),
                CreateStep("s3", AgentStepType.GenerateSql, "generate_sql"),
                CreateStep("s4", AgentStepType.ValidateSql, "validate_sql"),
                CreateStep("s5", AgentStepType.ExecuteSql, "execute_sql"),
                CreateStep("s6", AgentStepType.SummarizeResult, "summarize_result")
            ]
        };
    }

    private static AgentExecutionStep CreateStep(string stepId, AgentStepType stepType, string? toolName)
    {
        return new AgentExecutionStep
        {
            StepId = stepId,
            StepType = stepType,
            ToolName = toolName,
            ArgumentsJson = "{}",
            Status = AgentStepStatus.Pending
        };
    }
}

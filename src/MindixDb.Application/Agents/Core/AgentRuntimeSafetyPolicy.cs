using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentRuntimeSafetyPolicy : IAgentRuntimeSafetyPolicy
{
    private static readonly string[] DefaultAllowedTools =
    [
        "detect_intent",
        "find_schema_context",
        "generate_sql",
        "validate_sql",
        "execute_sql",
        "summarize_result"
    ];

    private static readonly AgentToolCategory[] DefaultAllowedCategories =
    [
        AgentToolCategory.ProjectContext,
        AgentToolCategory.Sql,
        AgentToolCategory.Response
    ];

    private readonly IConfiguration _configuration;
    private readonly ILogger<AgentRuntimeSafetyPolicy> _logger;
    private static readonly Dictionary<string, AgentToolCategory> ToolCategories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["detect_intent"] = AgentToolCategory.ProjectContext,
            ["find_schema_context"] = AgentToolCategory.ProjectContext,
            ["generate_sql"] = AgentToolCategory.Sql,
            ["validate_sql"] = AgentToolCategory.Sql,
            ["execute_sql"] = AgentToolCategory.Sql,
            ["summarize_result"] = AgentToolCategory.Response
        };

    public AgentRuntimeSafetyPolicy(
        IConfiguration configuration,
        ILogger<AgentRuntimeSafetyPolicy> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public AgentRuntimeSafetyPolicyResult GetEffectivePolicy(AgentExecutionContext context)
    {
        var maxStepCount = Math.Max(1, _configuration.GetValue<int?>("AgentRuntime:Safety:MaxStepCount") ?? 10);
        var maxResultRows = Math.Max(1, _configuration.GetValue<int?>("AgentRuntime:Safety:MaxResultRows") ?? 200);
        var timeoutSeconds = Math.Max(1, _configuration.GetValue<int?>("AgentRuntime:Safety:DefaultTimeoutSeconds") ?? 30);

        var configuredCategories = _configuration
            .GetSection("AgentRuntime:Safety:AllowedToolCategories")
            .Get<string[]>()
            ?? Array.Empty<string>();

        var allowedCategories = new List<AgentToolCategory>();
        if (configuredCategories.Length == 0)
        {
            allowedCategories.AddRange(DefaultAllowedCategories);
        }
        else
        {
            foreach (var categoryRaw in configuredCategories)
            {
                if (Enum.TryParse<AgentToolCategory>(categoryRaw, true, out var category))
                {
                    allowedCategories.Add(category);
                    continue;
                }

                _logger.LogWarning(
                    "Unknown safety category in configuration ignored. RunId: {RunId}, Category: {Category}",
                    context.RunId,
                    categoryRaw);
            }

            if (allowedCategories.Count == 0)
                allowedCategories.AddRange(DefaultAllowedCategories);
        }

        var allowedToolNames = (_configuration
                .GetSection("AgentRuntime:Safety:AllowedTools")
                .Get<string[]>()
            ?? DefaultAllowedTools)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AgentRuntimeSafetyPolicyResult
        {
            IsAllowed = true,
            MaxStepCount = maxStepCount,
            EffectiveRowLimit = maxResultRows,
            EffectiveTimeoutSeconds = timeoutSeconds,
            AllowedToolNames = allowedToolNames,
            AllowedCategories = allowedCategories.Distinct().ToList()
        };
    }

    public AgentRuntimeSafetyPolicyResult EvaluatePlan(AgentExecutionContext context, AgentExecutionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(plan);

        var result = GetEffectivePolicy(context);

        if (plan.Steps.Count > result.MaxStepCount)
        {
            result.Errors.Add(
                $"Plan has {plan.Steps.Count} steps which exceeds safety max {result.MaxStepCount}.");
        }

        foreach (var step in plan.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.ToolName))
            {
                result.Errors.Add($"Step '{step.StepId}' has empty tool name.");
                continue;
            }

            if (!result.AllowedToolNames.Contains(step.ToolName, StringComparer.OrdinalIgnoreCase))
                result.Errors.Add($"Step '{step.StepId}' uses blocked tool '{step.ToolName}'.");

            if (!ToolCategories.TryGetValue(step.ToolName, out var toolCategory))
            {
                result.Errors.Add($"Step '{step.StepId}' references unknown tool '{step.ToolName}'.");
                continue;
            }

            if (!result.AllowedCategories.Contains(toolCategory))
                result.Errors.Add($"Step '{step.StepId}' uses blocked category '{toolCategory}' via tool '{step.ToolName}'.");
        }

        result.IsAllowed = result.Errors.Count == 0;

        _logger.LogInformation(
            "Safety policy evaluated for plan. RunId: {RunId}, PlanId: {PlanId}, IsAllowed: {IsAllowed}, Errors: {ErrorCount}, MaxSteps: {MaxSteps}, MaxRows: {MaxRows}, Timeout: {Timeout}",
            context.RunId,
            plan.PlanId,
            result.IsAllowed,
            result.Errors.Count,
            result.MaxStepCount,
            result.EffectiveRowLimit,
            result.EffectiveTimeoutSeconds);

        return result;
    }

    public AgentRuntimeSafetyPolicyResult EvaluateStep(AgentExecutionContext context, AgentExecutionStep step, IAgentTool tool)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(tool);

        var result = GetEffectivePolicy(context);

        if (!result.AllowedToolNames.Contains(tool.Name, StringComparer.OrdinalIgnoreCase))
            result.Errors.Add($"Tool '{tool.Name}' is blocked by safety policy.");

        if (!result.AllowedCategories.Contains(tool.Category))
            result.Errors.Add($"Tool category '{tool.Category}' is blocked by safety policy.");

        result.IsAllowed = result.Errors.Count == 0;

        _logger.LogInformation(
            "Safety policy evaluated for step. RunId: {RunId}, StepId: {StepId}, Tool: {Tool}, Category: {Category}, IsAllowed: {IsAllowed}, Errors: {ErrorCount}",
            context.RunId,
            step.StepId,
            tool.Name,
            tool.Category,
            result.IsAllowed,
            result.Errors.Count);

        return result;
    }

    public AgentRuntimeSafetyPolicyResult EvaluateSqlExecution(AgentExecutionContext context, string sql)
    {
        ArgumentNullException.ThrowIfNull(context);

        var result = GetEffectivePolicy(context);

        if (!result.AllowedToolNames.Contains("execute_sql", StringComparer.OrdinalIgnoreCase))
            result.Errors.Add("SQL execution tool is blocked by safety policy.");

        if (context.DatabaseId <= 0)
            result.Errors.Add("DatabaseId is not set in execution context.");

        if (string.IsNullOrWhiteSpace(sql))
            result.Errors.Add("SQL is empty for execution.");

        if (!result.AllowedCategories.Contains(AgentToolCategory.Sql))
            result.Errors.Add("SQL tool category is blocked by safety policy.");

        result.IsAllowed = result.Errors.Count == 0;

        _logger.LogInformation(
            "Safety policy evaluated for SQL execution. RunId: {RunId}, IsAllowed: {IsAllowed}, MaxRows: {MaxRows}, Timeout: {Timeout}, Errors: {ErrorCount}",
            context.RunId,
            result.IsAllowed,
            result.EffectiveRowLimit,
            result.EffectiveTimeoutSeconds,
            result.Errors.Count);

        return result;
    }
}

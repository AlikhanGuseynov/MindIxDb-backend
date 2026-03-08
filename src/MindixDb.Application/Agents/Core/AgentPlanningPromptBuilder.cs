using System.Text;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core;

public class AgentPlanningPromptBuilder : IAgentPlanningPromptBuilder
{
    private static readonly AgentStepType[] AllowedStepTypes =
    [
        AgentStepType.DetectIntent,
        AgentStepType.FindSchemaContext,
        AgentStepType.GenerateSql,
        AgentStepType.ValidateSql,
        AgentStepType.ExecuteSql,
        AgentStepType.SummarizeResult
    ];

    private readonly IAgentToolDescriptorProvider _toolDescriptorProvider;
    private readonly ILogger<AgentPlanningPromptBuilder> _logger;

    public AgentPlanningPromptBuilder(
        IAgentToolDescriptorProvider toolDescriptorProvider,
        ILogger<AgentPlanningPromptBuilder> logger)
    {
        _toolDescriptorProvider = toolDescriptorProvider;
        _logger = logger;
    }

    public string BuildPrompt(AgentExecutionContext context)
    {
        var allEnabledTools = _toolDescriptorProvider.GetDescriptors(enabledOnly: true);
        var planningTools = allEnabledTools
            .Where(descriptor => descriptor.AllowedStepTypes.Any(stepType => AllowedStepTypes.Contains(stepType)))
            .OrderBy(descriptor => descriptor.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _logger.LogInformation(
            "Agent planning prompt tool metadata included. EnabledToolCount: {EnabledToolCount}, PlanningToolCount: {PlanningToolCount}",
            allEnabledTools.Count,
            planningTools.Count);

        var sb = new StringBuilder();
        sb.AppendLine("You are a planner for a deterministic SQL chat runtime.");
        sb.AppendLine("Return JSON only. No markdown, no commentary.");
        sb.AppendLine("Output format:");
        sb.AppendLine("{\"steps\":[{\"id\":\"s1\",\"type\":\"DetectIntent\",\"toolName\":\"detect_intent\",\"arguments\":{}}]}");
        sb.AppendLine("Allowed step types: " + string.Join(", ", AllowedStepTypes.Select(stepType => stepType.ToString())));
        sb.AppendLine("Allowed tool names for this planner: " + string.Join(", ", planningTools.Select(tool => tool.Name)));
        sb.AppendLine("Always produce a coherent plan ending with SummarizeResult.");
        sb.AppendLine("Do not invent new step types or tools.");
        sb.AppendLine();

        sb.AppendLine("Planner tool catalog (name | category | allowedStepTypes | tags | description):");
        foreach (var tool in planningTools)
        {
            var stepTypes = tool.AllowedStepTypes.Count == 0
                ? "none"
                : string.Join(", ", tool.AllowedStepTypes.Select(stepType => stepType.ToString()));

            var tags = tool.Tags.Count == 0 ? "none" : string.Join(", ", tool.Tags);
            sb.AppendLine($"- {tool.Name} | {tool.Category} | {stepTypes} | {tags} | {tool.Description}");
        }

        sb.AppendLine();
        sb.AppendLine("User message:");
        sb.AppendLine(context.UserMessage);
        sb.AppendLine();

        sb.AppendLine("Database type:");
        sb.AppendLine(context.DatabaseType ?? "unknown");
        sb.AppendLine();

        sb.AppendLine("Available tables (compact):");
        foreach (var table in context.AvailableTables.Take(30))
            sb.AppendLine($"- {table.Name}");

        sb.AppendLine();
        sb.AppendLine("Available columns (compact, max 80):");
        foreach (var column in context.AvailableColumns.Take(80))
            sb.AppendLine($"- {column.TableName}.{column.Name}");

        if (context.RelevantTables.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Known relevant tables:");
            foreach (var table in context.RelevantTables.Take(20))
                sb.AppendLine($"- {table}");
        }

        return sb.ToString();
    }
}

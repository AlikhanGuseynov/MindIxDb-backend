using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class ControllerPromptBuilderV2
{
    private const int MaxHistoryOps = 3;
    private const int TokenCharRatio = 4;
    private readonly int _maxPromptTokens;

    public ControllerPromptBuilderV2(IConfiguration config)
    {
        _maxPromptTokens = config.GetValue("Chat:ControllerMaxPromptTokens", 800);
    }

    public string BuildPrompt(ControllerInput input)
    {
        var previewRows = input.LastStepResult.PreviewRows;
        var previewLimits = new[] { 120, 60, 30, 10, 0 };
        foreach (var limit in previewLimits)
        {
            var prompt = BuildPromptWithLimit(input, previewRows, limit);
            if (EstimateTokens(prompt) <= _maxPromptTokens)
                return prompt;
        }

        throw new ControlledException("controller_prompt_limit_exceeded");
    }

    private string BuildPromptWithLimit(ControllerInput input, List<object?[]>? previewRows, int previewLimit)
    {
        var planSteps = input.Plan.Steps.Select(step => new
        {
            step.StepId,
            step.Type,
            step.Intent,
            step.ExpectedOutput,
            step.Status
        });

        var historyOps = input.PlanHistory?.Ops
            .TakeLast(MaxHistoryOps)
            .Select(op => new
            {
                op.OpId,
                op.Type,
                op.TriggerStepId,
                op.Reason,
                op.Payload
            })
            .ToList();

        var context = new
        {
            goal = input.Goal.Text,
            doneCriteria = input.DoneCriteria.Items,
            plan = planSteps,
            planHistory = historyOps,
            recentFindings = input.RecentFindings,
            lastStepResult = new
            {
                input.LastStepResult.StepId,
                input.LastStepResult.RowCount,
                input.LastStepResult.Schema,
                input.LastStepResult.SummaryTables,
                PreviewRows = TrimPreviewRows(previewRows, previewLimit),
                input.LastStepResult.QualityFlags,
                input.LastStepResult.DataVolume,
                input.LastStepResult.LlmPayload
            }
        };

        var payloadJson = JsonSerializer.Serialize(context, AgentJsonOptions.Default);

        var prompt = new StringBuilder();
        prompt.AppendLine("You are a decision engine for an analytics agent.");
        prompt.AppendLine("Return ONLY a single JSON object, no markdown, no extra text.");
        prompt.AppendLine("Do NOT output SQL, code, or reasoning.");
        prompt.AppendLine("Schema:");
        prompt.AppendLine("{");
        prompt.AppendLine("  \"decision\": \"CONTINUE | REPLAN | ASK_USER | STOP\",");
        prompt.AppendLine("  \"reason\": \"short explanation\",");
        prompt.AppendLine("  \"replanOps\": [");
        prompt.AppendLine("    { \"type\": \"addStep | replaceStep | skipStep | updateExpectedOutput\", \"triggerStepId\": \"s2\", \"reason\": \"why\", \"payload\": { } }");
        prompt.AppendLine("  ],");
        prompt.AppendLine("  \"askUser\": { \"text\": \"one concrete question\", \"reason\": \"ambiguous | missing_data | clarification\", \"relatedStepId\": \"s2\", \"options\": [\"optional\"] },");
        prompt.AppendLine("  \"stop\": { \"status\": \"COMPLETE | PARTIAL | BLOCKED\", \"why\": \"short reason\" }");
        prompt.AppendLine("}");
        prompt.AppendLine("Rules:");
        prompt.AppendLine("- Use replanOps ONLY when decision=REPLAN.");
        prompt.AppendLine("- Use askUser ONLY when decision=ASK_USER.");
        prompt.AppendLine("- Use stop ONLY when decision=STOP.");
        prompt.AppendLine("- No additional fields.");
        prompt.AppendLine("Context JSON:");
        prompt.AppendLine(payloadJson);

        return prompt.ToString();
    }

    private static List<object?[]>? TrimPreviewRows(List<object?[]>? previewRows, int previewLimit)
    {
        if (previewRows == null)
            return null;
        if (previewLimit <= 0)
            return null;
        if (previewRows.Count <= previewLimit)
            return previewRows;

        return previewRows.Take(previewLimit).ToList();
    }

    private static int EstimateTokens(string prompt)
    {
        return Math.Max(1, prompt.Length / TokenCharRatio);
    }
}

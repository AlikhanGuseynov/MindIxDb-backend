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
        prompt.AppendLine("Return ONLY a single JSON object. No markdown. No extra text.");
        prompt.AppendLine("Do NOT output SQL, code, chain-of-thought, or analysis.");
        prompt.AppendLine();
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
        prompt.AppendLine();
        prompt.AppendLine("Hard Rules (IMPORTANT):");
        prompt.AppendLine("- Prefer action over clarification. Default to CONTINUE whenever safe execution is possible.");
        prompt.AppendLine("- ASK_USER is ALLOWED ONLY if the task is BLOCKED (cannot proceed safely) and no reasonable default exists.");
        prompt.AppendLine("- If you can proceed with safe defaults (LIMIT, date range, top-N by revenue/count), you MUST choose CONTINUE, not ASK_USER.");
        prompt.AppendLine("- Do NOT ask preference questions like: 'top by revenue or count?' if either is acceptable. Proceed with a default and continue.");
        prompt.AppendLine("- REPLAN only when new steps are required due to failed step, missing tables/fields, or invalid assumptions discovered from results.");
        prompt.AppendLine("- STOP only when completed or impossible.");
        prompt.AppendLine();
        prompt.AppendLine("Default Assumptions (apply silently for decision-making):");
        prompt.AppendLine("- 'top N sales' => use revenue/total amount if a money-like field exists; otherwise use COUNT(*).");
        prompt.AppendLine("- If time range is not provided and a date column exists, assume last 30 days.");
        prompt.AppendLine("- Always prefer preview-safe execution: LIMIT 10..50; avoid heavy scans when unsure.");
        prompt.AppendLine("- If schema has multiple candidates, pick the highest-confidence mapping and CONTINUE; alternatives can be offered later by the main agent.");
        prompt.AppendLine();
        prompt.AppendLine("When ASK_USER is valid (BLOCKED examples):");
        prompt.AppendLine("- No table/field in schema matches the entity (e.g., 'sales') at all.");
        prompt.AppendLine("- The user request requires a missing parameter that changes meaning drastically and cannot be defaulted safely.");
        prompt.AppendLine("- Executing would be unsafe/heavy and no safe default exists.");
        prompt.AppendLine();
        prompt.AppendLine("Output Constraints:");
        prompt.AppendLine("- Use replanOps ONLY when decision=REPLAN.");
        prompt.AppendLine("- Use askUser ONLY when decision=ASK_USER.");
        prompt.AppendLine("- Use stop ONLY when decision=STOP.");
        prompt.AppendLine("- No additional fields.");
        prompt.AppendLine();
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

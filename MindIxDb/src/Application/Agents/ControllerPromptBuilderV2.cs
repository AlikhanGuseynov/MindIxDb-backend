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
        // _maxPromptTokens = config.GetValue("Chat:ControllerMaxPromptTokens", 800);
        _maxPromptTokens = 10000;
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
prompt.AppendLine("Decision Policy (NO-NAG / Analyst-first):");
prompt.AppendLine("- Default to CONTINUE whenever you can proceed with reasonable assumptions and safe execution.");
prompt.AppendLine("- ASK_USER is a last resort. Use it ONLY when you are truly BLOCKED (cannot proceed at all) or when any default would likely be wrong.");
prompt.AppendLine("- Never ask the user to choose between common BI variants (revenue vs count, all vs some categories, all vs some customers). Pick a default and CONTINUE.");
prompt.AppendLine("- Never mark the task as BLOCKED due to missing filters if safe defaults exist. Missing optional details is NOT 'missing_data'.");
prompt.AppendLine("- Prefer to CONTINUE with safe guards: LIMIT, preview queries, and reasonable time defaults.");
prompt.AppendLine("- REPLAN only when a step failed, schema mismatch was discovered, or results force a change in plan.");
prompt.AppendLine("- STOP only when completed or impossible due to missing schema/data.");
prompt.AppendLine();
prompt.AppendLine("Relative Time Resolution (IMPORTANT):");
prompt.AppendLine("- Resolve relative phrases automatically. Do NOT ask for exact dates if a default exists.");
prompt.AppendLine("- Examples: 'recent months' => last 3 full months with data; 'last months of 1997' => the latest 3 full months within 1997 that exist in data.");
prompt.AppendLine("- If a year is mentioned without months, use the latest available months inside that year (default 3 months).");
prompt.AppendLine();
prompt.AppendLine("Default Assumptions (apply silently for decision-making):");
prompt.AppendLine("- 'top N sales' => default metric is revenue/total amount if money-like fields exist; else COUNT(*).");
prompt.AppendLine("- If time range is missing and date column exists => default last 30 days, or last 3 full months for 'months' wording.");
prompt.AppendLine("- If categories/customers/segments are not specified => include ALL by default.");
prompt.AppendLine("- If multiple candidate entities/tables exist => pick the highest-confidence mapping and CONTINUE; alternatives can be offered later by the main agent.");
prompt.AppendLine("- Always prefer preview-safe execution: LIMIT 10..50; avoid heavy scans when unsure.");
prompt.AppendLine();
prompt.AppendLine("When ASK_USER is valid (only these cases):");
prompt.AppendLine("- No table/field in schema matches the requested entity at all (cannot map intent to schema).");
prompt.AppendLine("- The user request requires a mandatory parameter that cannot be defaulted safely (e.g., 'compare X vs Y' but X/Y not inferable).");
prompt.AppendLine("- Executing would be unsafe/heavy AND there is no safe preview/default to apply.");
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

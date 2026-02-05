using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public static class ReplanStrategyV1
{
    public static List<PlanOp> BuildOps(ControllerDecision decision, StepResultV2 result, Plan plan)
    {
        if (decision.Decision != ControllerDecisionType.Replan)
            return new List<PlanOp>();

        var ops = new List<PlanOp>();
        var triggerId = decision.TriggerStepId ?? plan.Steps.LastOrDefault()?.StepId;

        if (result.QualityFlags.Contains(StepResultQualityFlag.WeakSignal))
        {
            var drillStep = new PlanStep
            {
                StepId = GenerateStepId(plan, "drill"),
                Type = "ExecuteSql",
                Title = "Drill-down by dimension",
                Intent = "Fetch more detailed data using available dimensions",
                ExpectedOutput = "table",
                Status = PlanStepStatus.Pending,
                DependsOn = string.IsNullOrWhiteSpace(triggerId) ? null : new List<string> { triggerId }
            };

            ops.Add(new PlanOp
            {
                OpId = Guid.NewGuid().ToString(),
                Type = PlanOpType.AddStep,
                TriggerStepId = triggerId,
                Reason = "weakSignal",
                Payload = new PlanOpPayload
                {
                    AfterStepId = triggerId,
                    Step = drillStep
                },
                TimestampUtc = DateTime.UtcNow
            });
        }

        if (result.DataVolume == StepResultDataVolume.Large
            && (result.SummaryTables == null || result.SummaryTables.Count == 0))
        {
            ops.Add(new PlanOp
            {
                OpId = Guid.NewGuid().ToString(),
                Type = PlanOpType.UpdateExpectedOutput,
                TriggerStepId = triggerId,
                Reason = "large_without_summary",
                Payload = new PlanOpPayload
                {
                    TargetStepId = triggerId,
                    ExpectedOutput = "summary"
                },
                TimestampUtc = DateTime.UtcNow
            });
        }

        if (IsMissingEvidence(result))
        {
            var explainStep = new PlanStep
            {
                StepId = GenerateStepId(plan, "explain"),
                Type = "Explain",
                Title = "Clarify results",
                Intent = "Produce a short explanation for the latest result",
                ExpectedOutput = "text",
                Status = PlanStepStatus.Pending,
                DependsOn = string.IsNullOrWhiteSpace(triggerId) ? null : new List<string> { triggerId }
            };

            ops.Add(new PlanOp
            {
                OpId = Guid.NewGuid().ToString(),
                Type = PlanOpType.AddStep,
                TriggerStepId = triggerId,
                Reason = "missing_evidence",
                Payload = new PlanOpPayload
                {
                    AfterStepId = triggerId,
                    Step = explainStep
                },
                TimestampUtc = DateTime.UtcNow
            });
        }

        if (ops.Count < 3)
        {
            var redundant = FindRedundantStep(plan, triggerId);
            if (redundant != null)
            {
                ops.Add(new PlanOp
                {
                    OpId = Guid.NewGuid().ToString(),
                    Type = PlanOpType.SkipStep,
                    TriggerStepId = triggerId,
                    Reason = "redundant",
                    Payload = new PlanOpPayload
                    {
                        TargetStepId = redundant.StepId
                    },
                    TimestampUtc = DateTime.UtcNow
                });
            }
        }

        return ops.Take(3).ToList();
    }

    private static bool IsMissingEvidence(StepResultV2 result)
    {
        var hasFindings = result.LlmPayload?.KeyFindings?.Count > 0;
        return !hasFindings && result.Schema.Count == 0 && result.RowCount == 0;
    }

    private static PlanStep? FindRedundantStep(Plan plan, string? triggerId)
    {
        if (string.IsNullOrWhiteSpace(triggerId))
            return null;

        var index = plan.Steps.FindIndex(step => string.Equals(step.StepId, triggerId, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= plan.Steps.Count)
            return null;

        var next = plan.Steps[index + 1];
        if (string.Equals(next.Type, plan.Steps[index].Type, StringComparison.OrdinalIgnoreCase)
            && next.Status == PlanStepStatus.Pending)
            return next;

        return null;
    }

    private static string GenerateStepId(Plan plan, string prefix)
    {
        var counter = 1;
        while (true)
        {
            var id = $"{prefix}{counter}";
            if (!plan.Steps.Any(step => string.Equals(step.StepId, id, StringComparison.OrdinalIgnoreCase)))
                return id;
            counter++;
        }
    }
}

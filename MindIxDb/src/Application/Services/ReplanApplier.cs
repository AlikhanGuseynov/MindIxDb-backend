using MindIxDb.Application.Orchestration;
using System.Text.Json;

public interface IReplanApplier
{
    (AgentExecutionState State, IReadOnlyList<PlanHistoryOperation> Ops) Apply(
        AgentExecutionState state,
        IReadOnlyList<ReplanOperation> operations,
        string? triggerStepId,
        int expectedPlanVersion);
}

public sealed class ReplanApplier : IReplanApplier
{
    public (AgentExecutionState State, IReadOnlyList<PlanHistoryOperation> Ops) Apply(
        AgentExecutionState state,
        IReadOnlyList<ReplanOperation> operations,
        string? triggerStepId,
        int expectedPlanVersion)
    {
        if (state.Plan.Version != expectedPlanVersion)
            throw new Exception($"Plan version mismatch. Expected {expectedPlanVersion}, actual {state.Plan.Version}.");

        var snapshot = CloneState(state);
        var applied = new List<PlanHistoryOperation>();
        var order = snapshot.Plan.StepOrder.ToList();
        var steps = snapshot.Steps;
        var versionBefore = snapshot.Plan.Version;

        foreach (var op in operations)
        {
            switch (op.OpType)
            {
                case PlanOpType.AddStep:
                    if (op.StepPayload is null) throw new Exception("addStep requires step payload");
                    var addStep = JsonToPlanStep(op.StepPayload.Value);
                    steps[addStep.StepId] = addStep;
                    if (!order.Contains(addStep.StepId)) order.Add(addStep.StepId);
                    break;

                case PlanOpType.ReplaceStep:
                    if (string.IsNullOrWhiteSpace(op.TargetStepId) || !steps.ContainsKey(op.TargetStepId))
                        throw new Exception("replaceStep target not found");
                    if (op.StepPayload is null) throw new Exception("replaceStep requires step payload");
                    var repl = JsonToPlanStep(op.StepPayload.Value) with { StepId = op.TargetStepId };
                    steps[op.TargetStepId] = repl;
                    break;

                case PlanOpType.SkipStep:
                    if (string.IsNullOrWhiteSpace(op.TargetStepId) || !steps.TryGetValue(op.TargetStepId, out var step))
                        throw new Exception("skipStep target not found");
                    steps[op.TargetStepId] = step with
                    {
                        Status = AgentPlanStepStatus.Skipped,
                        FailureReason = op.ReasonText,
                        FinishedAtUtc = DateTime.UtcNow
                    };
                    break;

                case PlanOpType.UpdateExpectedOutput:
                    if (string.IsNullOrWhiteSpace(op.TargetStepId) || !steps.TryGetValue(op.TargetStepId, out var exist))
                        throw new Exception("updateExpectedOutput target not found");
                    steps[op.TargetStepId] = exist with { ExpectedOutput = op.ExpectedOutput };
                    break;

                default:
                    throw new Exception($"Unsupported operation: {op.OpType}");
            }

            var versionAfter = versionBefore + applied.Count + 1;
            applied.Add(new PlanHistoryOperation(
                Guid.NewGuid(),
                snapshot.Plan.PlanId,
                triggerStepId,
                op.OpType,
                op.ReasonCode,
                op.ReasonText,
                JsonSerializer.Serialize(op),
                "controller",
                DateTime.UtcNow,
                versionBefore + applied.Count,
                versionAfter));
        }

        snapshot.Plan = snapshot.Plan with
        {
            Version = versionBefore + applied.Count,
            UpdatedAtUtc = DateTime.UtcNow,
            StepOrder = order
        };

        return (snapshot, applied);
    }

    private static AgentExecutionState CloneState(AgentExecutionState state)
    {
        return new AgentExecutionState
        {
            Goal = state.Goal,
            DoneCriteria = state.DoneCriteria.ToList(),
            Plan = state.Plan,
            Steps = state.Steps.ToDictionary(kv => kv.Key, kv => kv.Value),
            StepResults = state.StepResults.ToDictionary(kv => kv.Key, kv => kv.Value),
            PendingQuestion = state.PendingQuestion,
            LastCompletedStepId = state.LastCompletedStepId,
            ResumeInputs = state.ResumeInputs.ToList(),
            UpdatedAtUtc = DateTime.UtcNow
        };
    }

    private static AgentPlanStep JsonToPlanStep(JsonElement payload)
    {
        var stepId = payload.GetProperty("stepId").GetString() ?? throw new Exception("stepId required");
        var type = payload.GetProperty("type").GetString() ?? throw new Exception("type required");
        var args = payload.TryGetProperty("args", out var argsEl) ? argsEl : JsonDocument.Parse("{}").RootElement;
        var depends = payload.TryGetProperty("dependsOn", out var depEl) && depEl.ValueKind == JsonValueKind.Array
            ? depEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToArray()
            : Array.Empty<string>();

        return new AgentPlanStep(
            stepId,
            type,
            args,
            null,
            depends,
            AgentPlanStepStatus.Pending,
            0,
            null,
            null,
            null);
    }
}

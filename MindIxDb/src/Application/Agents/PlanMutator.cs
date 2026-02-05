using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class PlanMutationResult
{
    public Plan? UpdatedPlan { get; init; }
    public string? Error { get; init; }
}

public static class PlanMutator
{
    public static PlanMutationResult Apply(Plan currentPlan, PlanOp op)
    {
        if (currentPlan.Steps.Count == 0)
            return new PlanMutationResult { Error = "Plan has no steps." };

        return op.Type switch
        {
            PlanOpType.AddStep => ApplyAddStep(currentPlan, op),
            PlanOpType.ReplaceStep => ApplyReplaceStep(currentPlan, op),
            PlanOpType.SkipStep => ApplySkipStep(currentPlan, op),
            PlanOpType.UpdateExpectedOutput => ApplyUpdateExpectedOutput(currentPlan, op),
            _ => new PlanMutationResult { Error = "Unsupported plan operation." }
        };
    }

    private static PlanMutationResult ApplyAddStep(Plan currentPlan, PlanOp op)
    {
        var payload = op.Payload;
        if (payload.Step is null)
            return new PlanMutationResult { Error = "AddStep requires payload.step." };

        if (currentPlan.Steps.Any(step => string.Equals(step.StepId, payload.Step.StepId, StringComparison.OrdinalIgnoreCase)))
            return new PlanMutationResult { Error = "StepId must be unique." };

        var index = FindStepIndex(currentPlan, payload.AfterStepId);
        if (index < 0)
            return new PlanMutationResult { Error = "afterStepId not found." };

        var updatedSteps = currentPlan.Steps.Select(step => CloneStep(step)).ToList();
        var newStep = CloneStep(payload.Step);
        if (newStep.DependsOn == null)
            newStep.DependsOn = new List<string>();
        if (!string.IsNullOrWhiteSpace(payload.AfterStepId)
            && !newStep.DependsOn.Contains(payload.AfterStepId, StringComparer.OrdinalIgnoreCase))
            newStep.DependsOn.Add(payload.AfterStepId!);

        updatedSteps.Insert(index + 1, newStep);
        return new PlanMutationResult { UpdatedPlan = new Plan { Steps = updatedSteps } };
    }

    private static PlanMutationResult ApplyReplaceStep(Plan currentPlan, PlanOp op)
    {
        var payload = op.Payload;
        if (payload.Step is null)
            return new PlanMutationResult { Error = "ReplaceStep requires payload.step." };

        var targetIndex = FindStepIndex(currentPlan, payload.TargetStepId);
        if (targetIndex < 0)
            return new PlanMutationResult { Error = "targetStepId not found." };

        var updatedSteps = currentPlan.Steps.Select(step => CloneStep(step)).ToList();
        var replacement = CloneStep(payload.Step);
        replacement.StepId = payload.TargetStepId ?? replacement.StepId;
        updatedSteps[targetIndex] = replacement;

        if (updatedSteps.Select(step => step.StepId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != updatedSteps.Count)
            return new PlanMutationResult { Error = "StepId must be unique after replace." };

        return new PlanMutationResult { UpdatedPlan = new Plan { Steps = updatedSteps } };
    }

    private static PlanMutationResult ApplySkipStep(Plan currentPlan, PlanOp op)
    {
        var targetId = op.Payload.TargetStepId;
        if (string.IsNullOrWhiteSpace(targetId))
            return new PlanMutationResult { Error = "SkipStep requires payload.targetStepId." };

        if (currentPlan.Steps.Any(step =>
                step.DependsOn != null && step.DependsOn.Contains(targetId, StringComparer.OrdinalIgnoreCase)
                && step.Status != PlanStepStatus.Skipped))
        {
            return new PlanMutationResult { Error = "Cannot skip step with active dependents." };
        }

        var updatedSteps = currentPlan.Steps.Select(step => CloneStep(step)).ToList();
        var target = updatedSteps.FirstOrDefault(step =>
            string.Equals(step.StepId, targetId, StringComparison.OrdinalIgnoreCase));
        if (target == null)
            return new PlanMutationResult { Error = "targetStepId not found." };

        target.Status = PlanStepStatus.Skipped;
        return new PlanMutationResult { UpdatedPlan = new Plan { Steps = updatedSteps } };
    }

    private static PlanMutationResult ApplyUpdateExpectedOutput(Plan currentPlan, PlanOp op)
    {
        var targetId = op.Payload.TargetStepId;
        if (string.IsNullOrWhiteSpace(targetId))
            return new PlanMutationResult { Error = "UpdateExpectedOutput requires payload.targetStepId." };

        if (string.IsNullOrWhiteSpace(op.Payload.ExpectedOutput))
            return new PlanMutationResult { Error = "UpdateExpectedOutput requires payload.expectedOutput." };

        var updatedSteps = currentPlan.Steps.Select(step => CloneStep(step)).ToList();
        var target = updatedSteps.FirstOrDefault(step =>
            string.Equals(step.StepId, targetId, StringComparison.OrdinalIgnoreCase));
        if (target == null)
            return new PlanMutationResult { Error = "targetStepId not found." };

        target.ExpectedOutput = op.Payload.ExpectedOutput!;
        return new PlanMutationResult { UpdatedPlan = new Plan { Steps = updatedSteps } };
    }

    private static int FindStepIndex(Plan plan, string? stepId)
    {
        if (string.IsNullOrWhiteSpace(stepId))
            return -1;

        return plan.Steps.FindIndex(step => string.Equals(step.StepId, stepId, StringComparison.OrdinalIgnoreCase));
    }

    private static PlanStep CloneStep(PlanStep step)
    {
        return new PlanStep
        {
            StepId = step.StepId,
            Type = step.Type,
            Title = step.Title,
            Intent = step.Intent,
            ExpectedOutput = step.ExpectedOutput,
            Status = step.Status,
            DependsOn = step.DependsOn is null ? null : new List<string>(step.DependsOn),
            DataVolume = step.DataVolume
        };
    }
}

using MindIxDb.Application.Orchestration;

public interface IAgentStateMutator
{
    AgentExecutionState MarkStepRunning(AgentExecutionState state, string stepId);
    AgentExecutionState MarkStepFinished(AgentExecutionState state, string stepId, AgentPlanStepStatus status, string? error);
    AgentExecutionState SetPlanStatus(AgentExecutionState state, AgentPlanStatus status);
    AgentExecutionState AttachPendingQuestion(AgentExecutionState state, AskUserPayload payload);
    AgentExecutionState ClearPendingQuestion(AgentExecutionState state);
    AgentExecutionState ApplyDecision(AgentExecutionState state, AgentControllerDecision decision);
}

public sealed class AgentStateMutator : IAgentStateMutator
{
    public AgentExecutionState MarkStepRunning(AgentExecutionState state, string stepId)
    {
        if (!state.Steps.TryGetValue(stepId, out var step)) return state;
        state.Steps[stepId] = step with
        {
            Status = AgentPlanStepStatus.Running,
            StartedAtUtc = DateTime.UtcNow,
            Attempt = step.Attempt + 1
        };
        return state;
    }

    public AgentExecutionState MarkStepFinished(AgentExecutionState state, string stepId, AgentPlanStepStatus status, string? error)
    {
        if (!state.Steps.TryGetValue(stepId, out var step)) return state;
        state.Steps[stepId] = step with
        {
            Status = status,
            FinishedAtUtc = DateTime.UtcNow,
            FailureReason = error
        };
        return state;
    }

    public AgentExecutionState SetPlanStatus(AgentExecutionState state, AgentPlanStatus status)
    {
        state.Plan = state.Plan with { Status = status, UpdatedAtUtc = DateTime.UtcNow };
        return state;
    }

    public AgentExecutionState AttachPendingQuestion(AgentExecutionState state, AskUserPayload payload)
    {
        state.PendingQuestion = payload;
        return state;
    }

    public AgentExecutionState ClearPendingQuestion(AgentExecutionState state)
    {
        state.PendingQuestion = null;
        return state;
    }

    public AgentExecutionState ApplyDecision(AgentExecutionState state, AgentControllerDecision decision)
    {
        if (decision.Decision == ControllerDecisionType.AskUser && decision.AskUserPayload != null)
        {
            state = AttachPendingQuestion(state, decision.AskUserPayload);
            return SetPlanStatus(state, AgentPlanStatus.Paused);
        }

        if (decision.Decision == ControllerDecisionType.Stop)
            return SetPlanStatus(state, AgentPlanStatus.Completed);

        return state;
    }
}

using MindIxDb.Application.Orchestration;

public interface IAgentObserver
{
    Task<AgentObservationDecision> ObserveAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentStepObservation observation,
        CancellationToken ct);
}

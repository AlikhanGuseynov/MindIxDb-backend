using MindIxDb.Application.Orchestration;

public interface IAgentOrchestrator
{
    Task<AgentRunOutcome> RunAsync(AgentExecutionContext context, CancellationToken ct);
}

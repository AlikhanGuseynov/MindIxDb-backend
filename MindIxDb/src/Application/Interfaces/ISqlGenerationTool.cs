using MindIxDb.Application.Orchestration;

public interface ISqlGenerationTool
{
    Task<AgentToolRequest> GenerateAsync(AgentExecutionContext context, AgentExecutionStep step, CancellationToken ct);
}

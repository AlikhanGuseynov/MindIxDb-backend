using MindIxDb.Application.Orchestration;

public interface ISqlExecutionTool
{
    Task<string> ExecuteAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentToolRequest request,
        CancellationToken ct);
}

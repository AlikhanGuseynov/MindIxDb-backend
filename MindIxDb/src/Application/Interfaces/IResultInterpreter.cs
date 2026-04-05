using MindIxDb.Application.Orchestration;

public interface IResultInterpreter
{
    Task<AgentStepObservation> InterpretAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentToolRequest request,
        string executionResult,
        CancellationToken ct);

    Task<string> BuildFinalAnswerAsync(AgentExecutionContext context, CancellationToken ct);
}

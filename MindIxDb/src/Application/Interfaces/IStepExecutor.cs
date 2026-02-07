using MindIxDb.Application.Orchestration;

public interface IStepExecutor
{
    Task<StepExecutionResult> ExecuteWithCheckpointsAsync(
        PlannedStep plannedStep,
        OrchestrationContext ctx,
        List<EdgeCase> predictedEdgeCases,
        CancellationToken ct);
}

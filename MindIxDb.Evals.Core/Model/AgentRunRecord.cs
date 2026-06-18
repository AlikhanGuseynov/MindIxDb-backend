using MindIxDb.Application.Orchestration;

namespace MindIxDb.Evals.Core.Model;

/// <summary>
/// Результат одного прогона агента по сценарию. Содержит всё, что нужно метрикам:
/// финальный исход, полный контекст расследования (гипотезы, evidence, противоречия),
/// историю планов и наблюдения по шагам.
/// </summary>
public sealed class AgentRunRecord
{
    public required string ScenarioId { get; init; }
    public required string VariantId { get; init; }
    public required AgentRunOutcome Outcome { get; init; }

    /// <summary>Полный контекст после прогона: Investigation, Results, PlanHistory, FinalAnswer.</summary>
    public required AgentExecutionContext Context { get; init; }

    public string? FinalAnswer => Context.FinalAnswer ?? Outcome.FinalAnswer;
    public AgentInvestigationState Investigation => Context.Investigation;

    public string? Error { get; init; }
    public TimeSpan Duration { get; init; }
}

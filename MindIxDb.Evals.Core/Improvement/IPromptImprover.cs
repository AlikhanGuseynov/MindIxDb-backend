using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Improvement;

/// <summary>Предложение правки промпта от улучшателя. Применение решает цикл (через gate), не сам улучшатель.</summary>
public sealed class ImprovementProposal
{
    public required string VariantId { get; init; }
    public required string NewIntro { get; init; }
    public string Rationale { get; init; } = string.Empty;
}

/// <summary>
/// Улучшатель: на основе провалившихся сценариев предлагает новую редакцию intro/guidance.
/// НЕ применяет изменения — только предлагает. Решение принимает ImprovementLoop по метрикам.
/// </summary>
public interface IPromptImprover
{
    Task<ImprovementProposal> ProposeAsync(
        PromptVariant current,
        string currentIntro,
        IReadOnlyList<ScenarioResult> failures,
        int iteration,
        CancellationToken ct = default);
}

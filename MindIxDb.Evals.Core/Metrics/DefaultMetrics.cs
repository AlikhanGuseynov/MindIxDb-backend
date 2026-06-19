namespace MindIxDb.Evals.Core.Metrics;

/// <summary>Стандартный набор метрик и critical-failure правил (Фаза 2, без LLM-судьи).</summary>
public static class DefaultMetrics
{
    public static readonly IReadOnlyList<IEvalMetric> Metrics = new IEvalMetric[]
    {
        new AnswerCorrectnessMetric(),
        new GroundednessMetric(),
        new HypothesisCoverageMetric(),
        new HypothesisTestingMetric(),
        new ContradictionDetectionMetric(),
        new IntentFramingMetric(),
        new EvidenceRelevanceMetric(),
        new ConfidenceCalibrationMetric()
    };

    /// <summary>
    /// Набор метрик, где детерминированный AnswerCorrectnessMetric заменён на семантический
    /// (LlmAnswerCorrectnessMetric) — устойчивый к перефразировке. Использовать, когда доступен LLM.
    /// </summary>
    public static IReadOnlyList<IEvalMetric> WithSemanticCorrectness(
        Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<string>> generate)
        => Metrics
            .Select(m => m is AnswerCorrectnessMetric ? new LlmAnswerCorrectnessMetric(generate) : m)
            .ToList();

    public static readonly IReadOnlyList<ICriticalFailureRule> Rules = new ICriticalFailureRule[]
    {
        new EmptyAnswerRule(),
        new HighConfidenceWithoutEvidenceRule(),
        new NoAnswerViolationRule(),
        new ForbiddenMentionRule()
    };
}

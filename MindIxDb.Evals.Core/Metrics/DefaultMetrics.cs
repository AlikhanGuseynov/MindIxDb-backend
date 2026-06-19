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

    public static readonly IReadOnlyList<ICriticalFailureRule> Rules = new ICriticalFailureRule[]
    {
        new EmptyAnswerRule(),
        new HighConfidenceWithoutEvidenceRule(),
        new NoAnswerViolationRule(),
        new ForbiddenMentionRule()
    };
}

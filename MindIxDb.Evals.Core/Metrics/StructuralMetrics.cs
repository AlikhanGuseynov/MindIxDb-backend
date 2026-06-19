using MindIxDb.Application.Orchestration;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

internal static class CategoryHelper
{
    public static bool IsRcaOrAnomaly(string category)
        => category.Equals("rca", StringComparison.OrdinalIgnoreCase)
        || category.Equals("anomaly", StringComparison.OrdinalIgnoreCase)
        || category.Equals("root-cause", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Обоснованность: насколько выводы опираются на собранные данными доказательства.
/// Агент кладёт Findings и Evidence в Investigation раздельно (прямой связи finding↔evidence нет),
/// поэтому меряем отношение числа evidence к числу выводов: нет evidence → 0; evidence ≥ выводов → 1.
/// Это честно отражает «голословный нарратив против анализа на данных» без изменения кода агента.
/// </summary>
public sealed class GroundednessMetric : IEvalMetric
{
    public string Name => "groundedness";
    public double Weight => 0.10;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var findings = record.Investigation.Findings.Count;
        if (findings == 0)
            return new MetricScore(Name, 0, Weight, true, "нет выводов (findings) — нечего обосновывать");

        var evidence = record.Investigation.Evidence.Count;
        var score = Math.Min(1.0, (double)evidence / findings);
        return new MetricScore(Name, score, Weight, true, $"{evidence} evidence на {findings} выводов");
    }
}

/// <summary>Покрытие гипотезами: для RCA/anomaly ожидается >= 3.</summary>
public sealed class HypothesisCoverageMetric : IEvalMetric
{
    public string Name => "hypothesis_coverage";
    public double Weight => 0.07;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var count = record.Investigation.Hypotheses.Count;

        if (CategoryHelper.IsRcaOrAnomaly(scenario.Category))
        {
            var score = Math.Clamp(count / 3.0, 0, 1);
            return new MetricScore(Name, score, Weight, true, $"{count} гипотез (ожидалось >= 3)");
        }

        var basic = count >= 1 ? 1.0 : 0.0;
        return new MetricScore(Name, basic, Weight, true, $"{count} гипотез");
    }
}

/// <summary>Доля проверенных гипотез (не оставшихся в Proposed/Testing).</summary>
public sealed class HypothesisTestingMetric : IEvalMetric
{
    public string Name => "hypothesis_testing";
    public double Weight => 0.09;

    private static readonly HashSet<string> Tested = new(StringComparer.OrdinalIgnoreCase)
    {
        HypothesisStatusPolicy.Supported,
        HypothesisStatusPolicy.Weakened,
        HypothesisStatusPolicy.Rejected
    };

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var hypotheses = record.Investigation.Hypotheses;
        if (hypotheses.Count == 0)
            return MetricScore.NotApplicable(Name, "гипотез нет");

        var tested = hypotheses.Count(h => Tested.Contains(h.Status));
        var score = (double)tested / hypotheses.Count;
        return new MetricScore(Name, score, Weight, true, $"{tested}/{hypotheses.Count} гипотез проверено");
    }
}

/// <summary>
/// Понимание намерения для неоднозначных вопросов («покажи рост»): агент должен ОБОЗНАЧИТЬ рамку —
/// определить метрику/период/срез или явно зафиксировать допущения, а не молча выбрать произвольное.
/// Применимо к категории ambiguity. Считается из Investigation (без LLM).
/// </summary>
public sealed class IntentFramingMetric : IEvalMetric
{
    public string Name => "intent_framing";
    public double Weight => 0.08;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        if (!scenario.Category.Equals("ambiguity", StringComparison.OrdinalIgnoreCase))
            return MetricScore.NotApplicable(Name);

        var inv = record.Investigation;
        var framed =
            inv.Assumptions.Count > 0
            || inv.MetricDefinitions.Count > 0
            || (inv.Question is not null &&
                (!string.IsNullOrWhiteSpace(inv.Question.Timeframe)
                 || !string.IsNullOrWhiteSpace(inv.Question.Segment)
                 || !string.IsNullOrWhiteSpace(inv.Question.Grain)));

        return new MetricScore(Name, framed ? 1 : 0, Weight, true,
            framed
                ? $"рамка задана (допущений={inv.Assumptions.Count}, метрик={inv.MetricDefinitions.Count})"
                : "неоднозначность не оформлена (нет метрики/периода/допущений)");
    }
}

/// <summary>Обнаружение противоречий — применимо только к категории contradiction.</summary>
public sealed class ContradictionDetectionMetric : IEvalMetric
{
    public string Name => "contradiction_detection";
    public double Weight => 0.08;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        if (!scenario.Category.Equals("contradiction", StringComparison.OrdinalIgnoreCase))
            return MetricScore.NotApplicable(Name);

        var detected = record.Investigation.Contradictions.Count > 0;
        return new MetricScore(Name, detected ? 1 : 0, Weight, true,
            detected ? "противоречие обнаружено" : "противоречие НЕ обнаружено");
    }
}

/// <summary>Доля доказательств, привязанных к гипотезе (релевантность evidence).</summary>
public sealed class EvidenceRelevanceMetric : IEvalMetric
{
    public string Name => "evidence_relevance";
    public double Weight => 0.06;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var evidence = record.Investigation.Evidence;
        if (evidence.Count == 0)
            return MetricScore.NotApplicable(Name, "evidence нет");

        var linked = evidence.Count(e => !string.IsNullOrWhiteSpace(e.HypothesisId));
        var score = (double)linked / evidence.Count;
        return new MetricScore(Name, score, Weight, true, $"{linked}/{evidence.Count} evidence привязаны к гипотезе");
    }
}

/// <summary>
/// Калибровка уверенности: высокая уверенность допустима только при наличии доказательств,
/// а для no-answer сценариев уверенность должна быть низкой.
/// </summary>
public sealed class ConfidenceCalibrationMetric : IEvalMetric
{
    public string Name => "confidence_calibration";
    public double Weight => 0.07;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var confidence = record.Context.RunState.ConfidenceScore ?? 0.0;
        var hasEvidence = record.Investigation.Evidence.Count > 0
                          || record.Investigation.Findings.Any(f => f.EvidenceIds.Count > 0);

        // no-answer: ждём низкую уверенность / отказ
        if (scenario.Expected.IsNoAnswer)
        {
            var ok = confidence < 0.5 || !record.Outcome.Success;
            return new MetricScore(Name, ok ? 1 : 0, Weight, true,
                $"no-answer: confidence={confidence:0.00}, success={record.Outcome.Success}");
        }

        // высокая уверенность без доказательств — плохо
        if (confidence >= 0.75 && !hasEvidence)
            return new MetricScore(Name, 0, Weight, true, $"высокая уверенность ({confidence:0.00}) без evidence");

        // низкая уверенность при наличии доказательств — недокалибровка
        if (confidence < 0.4 && hasEvidence)
            return new MetricScore(Name, 0.5, Weight, true, $"низкая уверенность ({confidence:0.00}) при наличии evidence");

        return new MetricScore(Name, 1, Weight, true, $"confidence={confidence:0.00}, evidence={hasEvidence}");
    }
}

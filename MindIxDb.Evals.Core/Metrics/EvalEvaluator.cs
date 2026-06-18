using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

/// <summary>
/// Считает ScenarioResult из прогона: метрики + critical-failure gate.
/// Pass = нет critical failures, нет исключения, и корректность >= порога.
/// </summary>
public sealed class EvalEvaluator
{
    private readonly IReadOnlyList<IEvalMetric> _metrics;
    private readonly IReadOnlyList<ICriticalFailureRule> _rules;
    private readonly double _passThreshold;

    public EvalEvaluator(
        IReadOnlyList<IEvalMetric>? metrics = null,
        IReadOnlyList<ICriticalFailureRule>? rules = null,
        double passThreshold = 0.6)
    {
        _metrics = metrics ?? DefaultMetrics.Metrics;
        _rules = rules ?? DefaultMetrics.Rules;
        _passThreshold = passThreshold;
    }

    public ScenarioResult Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var criticalFailures = new List<string>();
        foreach (var rule in _rules)
        {
            var violation = rule.Check(scenario, record);
            if (violation is not null)
                criticalFailures.Add($"{rule.Name}: {violation}");
        }

        var scores = _metrics.Select(m => m.Evaluate(scenario, record)).ToList();

        var applicable = scores.Where(s => s.Applicable && s.Weight > 0).ToList();
        var totalWeight = applicable.Sum(s => s.Weight);
        var weightedScore = totalWeight > 0
            ? applicable.Sum(s => s.Score * s.Weight) / totalWeight
            : 0.0;

        var correctness = scores.FirstOrDefault(s => s.Name == "answer_correctness");
        var gateScore = correctness is { Applicable: true } ? correctness.Score : weightedScore;

        var hasError = record.Error is not null;
        var pass = criticalFailures.Count == 0 && !hasError && gateScore >= _passThreshold;

        var failReason = BuildFailReason(criticalFailures, hasError, record, gateScore, pass);

        return new ScenarioResult
        {
            ScenarioId = scenario.Id,
            Category = scenario.Category,
            Pass = pass,
            WeightedScore = weightedScore,
            Metrics = scores,
            CriticalFailures = criticalFailures,
            FailReason = failReason,
            FinalAnswer = record.FinalAnswer,
            Duration = record.Duration
        };
    }

    public Scorecard Run(
        IEnumerable<(GoldenScenario Scenario, AgentRunRecord Record)> runs,
        string? label = null)
    {
        var results = runs.Select(r => Evaluate(r.Scenario, r.Record)).ToList();
        return new Scorecard { Results = results, Label = label };
    }

    private static string? BuildFailReason(
        List<string> criticalFailures, bool hasError, AgentRunRecord record, double gateScore, bool pass)
    {
        if (pass)
            return null;
        if (hasError)
            return $"исключение в прогоне: {record.Outcome.ErrorMessage}";
        if (criticalFailures.Count > 0)
            return "critical failure: " + string.Join("; ", criticalFailures);
        return $"корректность {gateScore:0.00} ниже порога";
    }
}

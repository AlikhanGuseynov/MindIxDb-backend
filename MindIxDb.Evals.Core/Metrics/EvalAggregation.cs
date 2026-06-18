using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

/// <summary>
/// Усреднение нескольких прогонов одного и того же набора — снимает шум LLM (прогон-к-прогону).
/// Оценки усредняются; PASS = большинство прогонов прошло и нет устойчивых critical failures;
/// critical считается устойчивым, если встречается в ≥ половине прогонов (разовые — шум).
/// </summary>
public static class EvalAggregation
{
    public static Scorecard AverageScorecards(IReadOnlyList<Scorecard> scorecards, string? label = null)
    {
        if (scorecards.Count == 0)
            return new Scorecard { Results = Array.Empty<ScenarioResult>(), Label = label };
        if (scorecards.Count == 1)
            return new Scorecard { Results = scorecards[0].Results, Label = label ?? scorecards[0].Label };

        var byScenario = scorecards
            .SelectMany(s => s.Results)
            .GroupBy(r => r.ScenarioId)
            .Select(g => Average(g.ToList()))
            .ToList();

        return new Scorecard { Results = byScenario, Label = label };
    }

    public static ScenarioResult Average(IReadOnlyList<ScenarioResult> repeats)
    {
        if (repeats.Count == 1)
            return repeats[0];

        var first = repeats[0];
        var n = repeats.Count;

        var weighted = repeats.Average(r => r.WeightedScore);
        var passCount = repeats.Count(r => r.Pass);

        var metrics = repeats
            .SelectMany(r => r.Metrics)
            .GroupBy(m => m.Name)
            .Select(g =>
            {
                var applicable = g.Where(m => m.Applicable).ToList();
                var score = applicable.Count > 0 ? applicable.Average(m => m.Score) : 0.0;
                return new MetricScore(
                    g.Key, score, g.First().Weight, applicable.Count > 0,
                    $"среднее по {applicable.Count}/{n} прогонам");
            })
            .ToList();

        // Устойчивые critical: правило сработало в ≥ половине прогонов.
        var criticals = repeats
            .SelectMany(r => r.CriticalFailures)
            .GroupBy(c => c.Split(':')[0].Trim())
            .Where(g => g.Count() * 2 >= n)
            .Select(g => g.First())
            .ToList();

        var pass = passCount * 2 >= n && criticals.Count == 0;

        return new ScenarioResult
        {
            ScenarioId = first.ScenarioId,
            Category = first.Category,
            Pass = pass,
            WeightedScore = weighted,
            Metrics = metrics,
            CriticalFailures = criticals,
            FailReason = pass ? null : $"среднее {weighted:0.00} по {n} прогонам, прошло {passCount}/{n}"
                                       + (criticals.Count > 0 ? $", устойчивые critical: {string.Join("; ", criticals)}" : ""),
            FinalAnswer = first.FinalAnswer,
            Duration = TimeSpan.FromSeconds(repeats.Sum(r => r.Duration.TotalSeconds))
        };
    }
}

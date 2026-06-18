using System.Text;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Reporting;

/// <summary>Текстовое представление scorecard для консоли/лога.</summary>
public static class ScorecardFormatter
{
    public static string Format(Scorecard scorecard, bool verbose = true)
    {
        var sb = new StringBuilder();
        var label = string.IsNullOrWhiteSpace(scorecard.Label) ? "scorecard" : scorecard.Label;
        sb.AppendLine($"=== {label} ===");
        sb.AppendLine($"Пройдено: {scorecard.Passed}/{scorecard.Total} | средняя оценка: {scorecard.WeightedAverage:0.000} | critical: {scorecard.CriticalFailureCount}");
        sb.AppendLine();

        foreach (var r in scorecard.Results)
        {
            var mark = r.Pass ? "PASS" : "FAIL";
            sb.AppendLine($"[{mark}] {r.ScenarioId} ({r.Category}) — score={r.WeightedScore:0.000}, {r.Duration.TotalSeconds:0.0}s");
            if (!r.Pass && !string.IsNullOrWhiteSpace(r.FailReason))
                sb.AppendLine($"       причина: {r.FailReason}");

            if (verbose)
            {
                foreach (var m in r.Metrics.Where(m => m.Applicable))
                    sb.AppendLine($"         - {m.Name}: {m.Score:0.00}  ({m.Detail})");
            }
        }

        return sb.ToString();
    }
}

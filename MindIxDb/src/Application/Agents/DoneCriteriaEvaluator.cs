using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class DoneCriteriaEvaluation
{
    public List<string> Completed { get; init; } = new();
    public List<string> Incomplete { get; init; } = new();
    public bool HasEvidence { get; init; }
}

public sealed class DoneCriterionEvaluation
{
    public string Item { get; init; } = string.Empty;
    public bool IsMet { get; init; }
    public string? Reason { get; init; }
}

public static class DoneCriteriaEvaluator
{
    public static DoneCriteriaEvaluation Evaluate(DoneCriteria criteria, StepResultV2 result)
    {
        var completed = new List<string>();
        var incomplete = new List<string>();

        var evidence = CollectEvidence(result);
        var hasEvidence = evidence.Count > 0 || result.RowCount > 0 || (result.PreviewRows?.Count > 0);

        foreach (var item in criteria.Items)
        {
            var tokens = ExtractTokens(item);
            var matched = tokens.Count > 0 && tokens.All(token =>
                evidence.Any(e => e.Contains(token, StringComparison.OrdinalIgnoreCase)));

            if (!matched && result.RowCount > 0)
            {
                matched = item.Contains("row", StringComparison.OrdinalIgnoreCase)
                          || item.Contains("rows", StringComparison.OrdinalIgnoreCase)
                          || item.Contains("строк", StringComparison.OrdinalIgnoreCase)
                          || item.Contains("запис", StringComparison.OrdinalIgnoreCase);
            }

            if (matched)
                completed.Add(item);
            else
                incomplete.Add(item);
        }

        return new DoneCriteriaEvaluation
        {
            Completed = completed,
            Incomplete = incomplete,
            HasEvidence = hasEvidence
        };
    }

    public static List<DoneCriterionEvaluation> EvaluateDetailed(
        DoneCriteria criteria,
        IReadOnlyList<StepResultV2> results)
    {
        var evidence = results.SelectMany(CollectEvidence).ToList();
        var evaluations = new List<DoneCriterionEvaluation>();

        foreach (var item in criteria.Items)
        {
            var tokens = ExtractTokens(item);
            var matched = tokens.Count > 0 && tokens.All(token =>
                evidence.Any(e => e.Contains(token, StringComparison.OrdinalIgnoreCase)));

            if (!matched && results.Any(r => r.RowCount > 0))
            {
                matched = item.Contains("row", StringComparison.OrdinalIgnoreCase)
                          || item.Contains("rows", StringComparison.OrdinalIgnoreCase)
                          || item.Contains("строк", StringComparison.OrdinalIgnoreCase)
                          || item.Contains("запис", StringComparison.OrdinalIgnoreCase);
            }

            evaluations.Add(new DoneCriterionEvaluation
            {
                Item = item,
                IsMet = matched,
                Reason = matched ? null : "No matching evidence found."
            });
        }

        return evaluations;
    }

    private static List<string> CollectEvidence(StepResultV2 result)
    {
        var evidence = new List<string>();

        if (result.LlmPayload?.KeyFindings != null)
            evidence.AddRange(result.LlmPayload.KeyFindings);

        if (result.LlmPayload?.Metrics != null)
            evidence.AddRange(result.LlmPayload.Metrics.Select(metric => metric.Name));

        if (result.Schema.Count > 0)
            evidence.AddRange(result.Schema.Select(column => column.Name));

        return evidence;
    }

    private static List<string> ExtractTokens(string text)
    {
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => token.Trim(',', '.', ';', ':', '!', '?', '"', '\'', '(', ')'))
            .Where(token => token.Length >= 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

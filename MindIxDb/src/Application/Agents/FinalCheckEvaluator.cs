using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public static class FinalCheckEvaluator
{
    public static FinalCheck Evaluate(
        Goal goal,
        DoneCriteria doneCriteria,
        Plan plan,
        PlanHistory history,
        List<StepResultV2> stepResults)
    {
        var criteria = DoneCriteriaEvaluator.EvaluateDetailed(doneCriteria, stepResults);
        var completed = criteria.Where(c => c.IsMet).Select(c => c.Item).ToList();
        var incomplete = criteria.Where(c => !c.IsMet).Select(c => c.Item).ToList();

        var blockers = BuildBlockers(stepResults);
        var evidence = BuildEvidence(stepResults);

        var allDone = incomplete.Count == 0;
        var planComplete = plan.Steps.All(step => step.Status is PlanStepStatus.Done or PlanStepStatus.Skipped);

        var status = FinalCheckStatus.Partial;
        if (allDone && blockers.Count == 0 && planComplete)
            status = FinalCheckStatus.Complete;
        else if (blockers.Count > 0)
            status = FinalCheckStatus.Blocked;

        return new FinalCheck
        {
            Status = status,
            CompletedCriteria = completed,
            IncompleteCriteria = incomplete,
            Blockers = blockers.Count == 0 ? null : blockers,
            Evidence = evidence.Count == 0 ? null : evidence,
            GeneratedAtUtc = DateTime.UtcNow
        };
    }

    private static List<string> BuildBlockers(IEnumerable<StepResultV2> results)
    {
        var blockers = new List<string>();
        foreach (var result in results)
        {
            if (result.QualityFlags.Contains(StepResultQualityFlag.Error))
                blockers.Add($"Error detected in step {result.StepId ?? "unknown"}.");
            if (result.RowCount == 0)
                blockers.Add($"No data returned for step {result.StepId ?? "unknown"}.");
        }

        return blockers.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> BuildEvidence(IEnumerable<StepResultV2> results)
    {
        var evidence = new List<string>();
        foreach (var result in results)
        {
            if (evidence.Count >= 6)
                break;

            if (result.RowCount > 0)
                evidence.Add($"Rows present in step {result.StepId ?? "unknown"} (rowCount={result.RowCount}).");

            var topValues = result.SummaryTables?.FirstOrDefault(table =>
                string.Equals(table.Name, "topValues", StringComparison.OrdinalIgnoreCase));
            if (topValues?.Rows.Count > 0)
            {
                var row = topValues.Rows[0];
                if (row.Length >= 3)
                    evidence.Add($"Top value {row[1]} in step {result.StepId ?? "unknown"}.");
            }
        }

        return evidence;
    }
}

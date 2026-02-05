using System.Text.RegularExpressions;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public static class AgentContractValidator
{
    private static readonly Regex SentenceSplitRegex = new("[.!?]+", RegexOptions.Compiled);
    private static readonly Regex SelectRegex = new("\\bselect\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StepRegex = new("\\bstep(s)?\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex EnumerationRegex = new(
        "(^|\\n)\\s*(\\d+[\\).]|[-*•])",
        RegexOptions.Multiline | RegexOptions.Compiled);

    public static List<string> ValidateGoal(Goal goal)
    {
        var errors = new List<string>();
        if (goal is null)
        {
            errors.Add("Goal is required.");
            return errors;
        }

        var text = goal.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add("Goal text is required.");
            return errors;
        }

        var sentences = SentenceSplitRegex
            .Split(text)
            .Select(segment => segment.Trim())
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .ToList();

        if (sentences.Count is < 1 or > 2)
            errors.Add("Goal must be 1-2 sentences.");

        if (SelectRegex.IsMatch(text))
            errors.Add("Goal must not include SELECT.");

        if (StepRegex.IsMatch(text))
            errors.Add("Goal must not reference steps.");

        if (EnumerationRegex.IsMatch(text))
            errors.Add("Goal must not be an enumeration.");

        return errors;
    }

    public static List<string> ValidateDoneCriteria(DoneCriteria criteria)
    {
        var errors = new List<string>();
        if (criteria is null)
        {
            errors.Add("DoneCriteria is required.");
            return errors;
        }

        var items = criteria.Items ?? new List<string>();
        if (items.Count is < 3 or > 6)
            errors.Add("DoneCriteria must contain 3-6 items.");

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index]?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(item))
                errors.Add($"DoneCriteria item {index + 1} is empty.");
            else if (item.Length > 140)
                errors.Add($"DoneCriteria item {index + 1} exceeds 140 characters.");
        }

        return errors;
    }

    public static List<string> ValidatePlan(Plan plan)
    {
        var errors = new List<string>();
        if (plan is null)
        {
            errors.Add("Plan is required.");
            return errors;
        }

        if (plan.Steps is null || plan.Steps.Count == 0)
        {
            errors.Add("Plan must contain at least one step.");
            return errors;
        }

        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            var label = string.IsNullOrWhiteSpace(step.StepId) ? $"#{index + 1}" : step.StepId;

            if (string.IsNullOrWhiteSpace(step.StepId))
                errors.Add($"PlanStep {label} is missing stepId.");
            if (string.IsNullOrWhiteSpace(step.Type))
                errors.Add($"PlanStep {label} is missing type.");
            if (string.IsNullOrWhiteSpace(step.Title))
                errors.Add($"PlanStep {label} is missing title.");
            if (string.IsNullOrWhiteSpace(step.Intent))
                errors.Add($"PlanStep {label} is missing intent.");
            if (string.IsNullOrWhiteSpace(step.ExpectedOutput))
                errors.Add($"PlanStep {label} is missing expectedOutput.");

            if (step.DependsOn is { Count: > 0 })
            {
                for (var depIndex = 0; depIndex < step.DependsOn.Count; depIndex++)
                {
                    if (string.IsNullOrWhiteSpace(step.DependsOn[depIndex]))
                        errors.Add($"PlanStep {label} has empty dependsOn entry.");
                }
            }

            if (string.Equals(step.ExpectedOutput, "detail", StringComparison.OrdinalIgnoreCase)
                && step.DataVolume == DataVolumeHint.Large)
            {
                errors.Add($"Warning: PlanStep {label} expects detailed output with large data volume.");
            }
        }

        return errors;
    }
}

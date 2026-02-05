using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class ControllerV1 : IController
{
    public ControllerDecision Decide(ControllerInput input)
    {
        var lastResult = input.LastStepResult;
        var criteriaEvaluation = DoneCriteriaEvaluator.Evaluate(input.DoneCriteria, lastResult);

        if (lastResult.QualityFlags.Contains(StepResultQualityFlag.Ambiguous)
            || !criteriaEvaluation.HasEvidence
            || !SchemaSupportsGoal(input.Goal, lastResult))
        {
            return new ControllerDecision
            {
                Decision = ControllerDecisionType.AskUser,
                Reason = "Нужно уточнение для корректной интерпретации результата.",
                Notes = BuildNotes(criteriaEvaluation)
            };
        }

        if (lastResult.QualityFlags.Contains(StepResultQualityFlag.WeakSignal)
            || (lastResult.DataVolume == StepResultDataVolume.Large
                && (lastResult.SummaryTables == null || lastResult.SummaryTables.Count == 0))
            || HasDrillDownSignal(lastResult))
        {
            return new ControllerDecision
            {
                Decision = ControllerDecisionType.Replan,
                Reason = "Нужна детализация результатов, текущих данных недостаточно.",
                Notes = BuildNotes(criteriaEvaluation)
            };
        }

        if (lastResult.QualityFlags.Contains(StepResultQualityFlag.Error)
            || criteriaEvaluation.Incomplete.Count == 0
            || PlanHasNoRemainingValue(input.Plan))
        {
            return new ControllerDecision
            {
                Decision = ControllerDecisionType.Stop,
                Reason = "Достигнуты критерии завершения или дальнейшие шаги не добавляют ценности.",
                Notes = BuildNotes(criteriaEvaluation)
            };
        }

        return new ControllerDecision
        {
            Decision = ControllerDecisionType.Continue,
            Reason = "Продолжаем выполнение плана.",
            Notes = BuildNotes(criteriaEvaluation)
        };
    }

    private static bool SchemaSupportsGoal(Goal goal, StepResultV2 result)
    {
        if (result.Schema.Count == 0)
            return false;

        var keywords = goal.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => token.Trim(',', '.', ';', ':', '!', '?'))
            .Where(token => token.Length >= 4)
            .ToList();

        if (keywords.Count == 0)
            return true;

        var schemaNames = result.Schema.Select(column => column.Name).ToList();
        return keywords.Any(keyword => schemaNames.Any(name =>
            name.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool HasDrillDownSignal(StepResultV2 result)
    {
        var numericSummary = result.SummaryTables?.FirstOrDefault(
            table => string.Equals(table.Name, "numericSummary", StringComparison.OrdinalIgnoreCase));
        if (numericSummary == null)
            return false;

        foreach (var row in numericSummary.Rows)
        {
            if (row.Length < 4)
                continue;

            if (!TryToDouble(row[1], out var min) || !TryToDouble(row[2], out var max) ||
                !TryToDouble(row[3], out var avg))
                continue;

            if (max > avg * 3 && max - min > 0)
                return true;
        }

        return false;
    }

    private static bool PlanHasNoRemainingValue(Plan plan)
    {
        return plan.Steps.All(step => step.Status is PlanStepStatus.Done or PlanStepStatus.Skipped);
    }

    private static List<string>? BuildNotes(DoneCriteriaEvaluation evaluation)
    {
        var notes = new List<string>();
        if (evaluation.Completed.Count > 0)
            notes.Add($"Критерии выполнены: {evaluation.Completed.Count}.");
        if (evaluation.Incomplete.Count > 0)
            notes.Add($"Критерии не выполнены: {evaluation.Incomplete.Count}.");
        return notes.Count == 0 ? null : notes;
    }

    private static bool TryToDouble(object? value, out double number)
    {
        switch (value)
        {
            case null:
                number = 0;
                return false;
            case byte b:
                number = b;
                return true;
            case sbyte sb:
                number = sb;
                return true;
            case short s:
                number = s;
                return true;
            case ushort us:
                number = us;
                return true;
            case int i:
                number = i;
                return true;
            case uint ui:
                number = ui;
                return true;
            case long l:
                number = l;
                return true;
            case ulong ul:
                number = ul;
                return true;
            case float f:
                number = f;
                return true;
            case double d:
                number = d;
                return true;
            case decimal dec:
                number = (double)dec;
                return true;
            case string s when double.TryParse(s, out var parsed):
                number = parsed;
                return true;
            default:
                number = 0;
                return false;
        }
    }
}

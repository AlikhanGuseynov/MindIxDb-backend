using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public static class StepResultQualityEvaluator
{
    public static List<StepResultQualityFlag> Evaluate(StepResultV2 result, bool hasError)
    {
        var flags = new List<StepResultQualityFlag>();

        if (hasError)
            flags.Add(StepResultQualityFlag.Error);

        if (result.RowCount == 0)
            flags.Add(StepResultQualityFlag.Empty);

        if (result.RowCount < 5)
            flags.Add(StepResultQualityFlag.WeakSignal);

        if (HasWeakSignalAggregates(result))
            flags.Add(StepResultQualityFlag.WeakSignal);

        if (HasAmbiguity(result))
            flags.Add(StepResultQualityFlag.Ambiguous);

        return flags.Distinct().ToList();
    }

    private static bool HasWeakSignalAggregates(StepResultV2 result)
    {
        var numericTable = FindSummaryTable(result, "numericSummary");
        if (numericTable is null)
            return false;

        foreach (var row in numericTable.Rows)
        {
            if (row.Length < 4)
                continue;

            if (!TryToDouble(row[1], out var min) || !TryToDouble(row[2], out var max))
                continue;

            var delta = Math.Abs(max - min);
            var baseline = Math.Max(Math.Abs(min), Math.Abs(max));
            if (delta <= Math.Max(0.01 * (baseline + 1), 1e-6))
                return true;
        }

        return false;
    }

    private static bool HasAmbiguity(StepResultV2 result)
    {
        var numericTable = FindSummaryTable(result, "numericSummary");
        if (numericTable != null)
        {
            foreach (var row in numericTable.Rows)
            {
                if (row.Length < 4)
                    continue;

                if (!TryToDouble(row[1], out var min) || !TryToDouble(row[2], out var max) ||
                    !TryToDouble(row[3], out var avg))
                    continue;

                if (min > max || avg < min || avg > max)
                    return true;
            }
        }

        var topValues = FindSummaryTable(result, "topValues");
        if (topValues != null)
        {
            foreach (var row in topValues.Rows)
            {
                if (row.Length < 3)
                    continue;

                if (!TryToDouble(row[2], out var count))
                    continue;

                if (count > result.RowCount)
                    return true;
            }
        }

        return false;
    }

    private static StepResultSummaryTable? FindSummaryTable(StepResultV2 result, string name)
    {
        return result.SummaryTables?.FirstOrDefault(
            table => string.Equals(table.Name, name, StringComparison.OrdinalIgnoreCase));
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

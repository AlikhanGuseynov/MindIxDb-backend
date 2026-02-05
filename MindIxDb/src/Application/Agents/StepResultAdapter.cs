using System.Text.Json;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public static class StepResultAdapter
{
    private const int LargeDataThreshold = 1000;
    private const int PreviewLimit = 120;

    public static StepResultV2 FromStepResult(StepResult? result, Exception? exception = null)
    {
        var hasError = exception != null;
        if (result is null)
        {
            var errorResult = CreateEmptyResult();
            errorResult.StepId = null;
            errorResult.QualityFlags = StepResultQualityEvaluator.Evaluate(errorResult, hasError: true);
            return errorResult;
        }

        if (string.Equals(result.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
            return BuildFromTableResult(result, exception);

        var fallback = CreateEmptyResult();
        fallback.StepId = result.StepId;
        fallback.QualityFlags = StepResultQualityEvaluator.Evaluate(fallback, hasError);
        return fallback;
    }

    private static StepResultV2 BuildFromTableResult(StepResult result, Exception? exception)
    {
        var hasError = exception != null;
        if (result.Data is not string tableJson)
        {
            var fallback = CreateEmptyResult();
            fallback.QualityFlags = StepResultQualityEvaluator.Evaluate(fallback, hasError);
            return fallback;
        }

        using var doc = JsonDocument.Parse(tableJson);
        var root = doc.RootElement;

        if (root.TryGetProperty("error", out _))
        {
            var errorResult = CreateEmptyResult();
            errorResult.QualityFlags = StepResultQualityEvaluator.Evaluate(errorResult, hasError: true);
            return errorResult;
        }

        var schema = ExtractSchema(root);
        var rows = ExtractRows(root);
        var rowCount = ExtractRowCount(root, rows.Count);

        var resultV2 = new StepResultV2
        {
            StepId = result.StepId,
            RowCount = rowCount,
            Schema = schema,
            DataVolume = rowCount > LargeDataThreshold
                ? StepResultDataVolume.Large
                : rowCount > 200
                    ? StepResultDataVolume.Medium
                    : StepResultDataVolume.Small,
            PreviewRows = BuildPreviewRows(rows)
        };

        if (rowCount > LargeDataThreshold)
        {
            resultV2.SummaryTables = BuildSummaryTables(schema, rows, rowCount);
        }

        resultV2.QualityFlags = StepResultQualityEvaluator.Evaluate(resultV2, hasError);
        return resultV2;
    }

    private static StepResultV2 CreateEmptyResult()
    {
        return new StepResultV2
        {
            StepId = null,
            RowCount = 0,
            Schema = new List<StepResultColumnSchema>(),
            PreviewRows = new List<object?[]>(),
            DataVolume = StepResultDataVolume.Small
        };
    }

    private static List<StepResultColumnSchema> ExtractSchema(JsonElement root)
    {
        var schema = new List<StepResultColumnSchema>();
        if (!root.TryGetProperty("columns", out var columnsEl) || columnsEl.ValueKind != JsonValueKind.Array)
            return schema;

        foreach (var col in columnsEl.EnumerateArray())
        {
            switch (col.ValueKind)
            {
                case JsonValueKind.String:
                    var name = col.GetString();
                    if (!string.IsNullOrWhiteSpace(name))
                        schema.Add(new StepResultColumnSchema { Name = name, Type = "unknown" });
                    break;
                case JsonValueKind.Object:
                    var columnName = col.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                    var typeName = col.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(columnName))
                    {
                        schema.Add(new StepResultColumnSchema
                        {
                            Name = columnName,
                            Type = string.IsNullOrWhiteSpace(typeName) ? "unknown" : typeName!
                        });
                    }
                    break;
            }
        }

        return schema;
    }

    private static List<object?[]> ExtractRows(JsonElement root)
    {
        if (!root.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
            return new List<object?[]>();

        return JsonSerializer.Deserialize<List<object?[]>>(rowsEl.GetRawText()) ?? new List<object?[]>();
    }

    private static int ExtractRowCount(JsonElement root, int fallbackCount)
    {
        if (root.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.ValueKind == JsonValueKind.Number)
            return rowCountEl.GetInt32();

        return fallbackCount;
    }

    private static List<object?[]> BuildPreviewRows(IReadOnlyList<object?[]> rows)
    {
        if (rows.Count == 0)
            return new List<object?[]>();

        if (rows.Count <= PreviewLimit)
            return rows.Select(row => row.ToArray()).ToList();

        var preview = new List<object?[]>(PreviewLimit);
        var head = rows.Take(40).ToList();
        var tail = rows.TakeLast(40).ToList();

        preview.AddRange(head.Select(row => row.ToArray()));

        var remaining = rows.Skip(40).Take(rows.Count - 80).ToList();
        var random = new Random(0);
        var remainingSlots = PreviewLimit - preview.Count - tail.Count;
        if (remainingSlots > 0 && remaining.Count > 0)
        {
            var indices = Enumerable.Range(0, remaining.Count)
                .OrderBy(_ => random.Next())
                .Take(remainingSlots);

            foreach (var index in indices)
                preview.Add(remaining[index].ToArray());
        }

        preview.AddRange(tail.Select(row => row.ToArray()));

        return preview.Take(PreviewLimit).ToList();
    }

    private static List<StepResultSummaryTable> BuildSummaryTables(
        IReadOnlyList<StepResultColumnSchema> schema,
        IReadOnlyList<object?[]> rows,
        int rowCount)
    {
        var tables = new List<StepResultSummaryTable>
        {
            new()
            {
                Name = "count",
                Columns = new List<string> { "rowCount" },
                Rows = new List<object?[]> { new object?[] { rowCount } }
            }
        };

        var numericTable = BuildNumericSummary(schema, rows);
        if (numericTable.Rows.Count > 0)
            tables.Add(numericTable);

        var topValuesTable = BuildTopValuesSummary(schema, rows, rowCount);
        if (topValuesTable.Rows.Count > 0)
            tables.Add(topValuesTable);

        return tables;
    }

    private static StepResultSummaryTable BuildNumericSummary(
        IReadOnlyList<StepResultColumnSchema> schema,
        IReadOnlyList<object?[]> rows)
    {
        var table = new StepResultSummaryTable
        {
            Name = "numericSummary",
            Columns = new List<string> { "column", "min", "max", "avg" },
            Rows = new List<object?[]>()
        };

        for (var colIndex = 0; colIndex < schema.Count; colIndex++)
        {
            var values = rows
                .Select(row => row.Length > colIndex ? row[colIndex] : null)
                .Select(value => TryToDouble(value, out var number) ? (double?)number : null)
                .Where(value => value.HasValue)
                .Select(value => value!.Value)
                .ToList();

            if (values.Count == 0)
                continue;

            var min = values.Min();
            var max = values.Max();
            var avg = values.Average();

            table.Rows.Add(new object?[] { schema[colIndex].Name, min, max, avg });
        }

        return table;
    }

    private static StepResultSummaryTable BuildTopValuesSummary(
        IReadOnlyList<StepResultColumnSchema> schema,
        IReadOnlyList<object?[]> rows,
        int rowCount)
    {
        var table = new StepResultSummaryTable
        {
            Name = "topValues",
            Columns = new List<string> { "column", "value", "count" },
            Rows = new List<object?[]>()
        };

        var columnIndexes = Enumerable.Range(0, schema.Count)
            .Where(index => IsCategoricalColumn(rows, index))
            .Take(6)
            .ToList();

        foreach (var colIndex in columnIndexes)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (row.Length <= colIndex)
                    continue;

                var value = row[colIndex]?.ToString();
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                counts[value] = counts.TryGetValue(value, out var existing) ? existing + 1 : 1;
            }

            foreach (var (value, count) in counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Take(10))
            {
                table.Rows.Add(new object?[] { schema[colIndex].Name, value, count });
            }
        }

        if (table.Rows.Count == 0 && rowCount > 0)
        {
            table.Rows.Add(new object?[] { "(none)", "(none)", 0 });
        }

        return table;
    }

    private static bool IsCategoricalColumn(IReadOnlyList<object?[]> rows, int colIndex)
    {
        var inspected = 0;
        var numericCount = 0;

        foreach (var row in rows)
        {
            if (row.Length <= colIndex)
                continue;

            inspected++;
            if (TryToDouble(row[colIndex], out _))
                numericCount++;

            if (inspected >= 50)
                break;
        }

        if (inspected == 0)
            return false;

        return numericCount / (double)inspected < 0.3;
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

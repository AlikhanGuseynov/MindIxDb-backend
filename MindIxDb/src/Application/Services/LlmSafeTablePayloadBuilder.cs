using System.Globalization;
using System.Text.Json;
using MindIxDb.Application.Orchestration;

public interface ILlmSafeTablePayloadBuilder
{
    LlmSafeTableSummary Build(string tableJson, int previewRowsLimit = 120);
}

public sealed class LlmSafeTablePayloadBuilder : ILlmSafeTablePayloadBuilder
{
    public const int MaxPreviewRows = 120;
    public const int AutoSummaryThreshold = 1000;
    private const int MaxCellChars = 200;

    public LlmSafeTableSummary Build(string tableJson, int previewRowsLimit = MaxPreviewRows)
    {
        previewRowsLimit = Math.Min(MaxPreviewRows, Math.Max(1, previewRowsLimit));

        using var doc = JsonDocument.Parse(tableJson);
        var root = doc.RootElement;
        var columns = ParseColumns(root);
        var rowsEl = root.TryGetProperty("rows", out var r) && r.ValueKind == JsonValueKind.Array
            ? r
            : throw new Exception("ExecuteSql result missing 'rows'");

        var allRows = rowsEl.EnumerateArray()
            .Select(x => JsonSerializer.Deserialize<object?[]>(x.GetRawText()) ?? Array.Empty<object?>())
            .ToList();

        var rowCount = root.TryGetProperty("rowCount", out var rc) && rc.ValueKind == JsonValueKind.Number
            ? rc.GetInt32()
            : allRows.Count;
        var truncated = root.TryGetProperty("truncated", out var tr) && tr.ValueKind == JsonValueKind.True;

        var previewRows = rowCount > AutoSummaryThreshold
            ? BuildCompositeSample(allRows, columns, previewRowsLimit)
            : allRows.Take(previewRowsLimit).Select(SanitizeRow).ToList();

        object? aggregateSummary = null;
        object? samplingManifest = null;

        if (rowCount > AutoSummaryThreshold)
        {
            aggregateSummary = BuildAggregateSummary(columns, allRows, rowCount);
            samplingManifest = new
            {
                policy = "top+anomaly+random+extremes",
                quotas = new { top = 30, anomaly = 30, random = 30, extremes = 30 },
                selected = previewRows.Count,
                seed = ComputeSeed(columns, rowCount)
            };
        }

        return new LlmSafeTableSummary(
            columns,
            previewRows,
            previewRowsLimit,
            rowCount,
            truncated,
            aggregateSummary,
            samplingManifest);
    }

    private static List<string> ParseColumns(JsonElement root)
    {
        if (!root.TryGetProperty("columns", out var columnsEl) || columnsEl.ValueKind != JsonValueKind.Array)
            throw new Exception("ExecuteSql result missing 'columns'");

        var columns = new List<string>();
        foreach (var col in columnsEl.EnumerateArray())
        {
            if (col.ValueKind == JsonValueKind.String)
            {
                var name = col.GetString();
                if (!string.IsNullOrWhiteSpace(name)) columns.Add(name);
                continue;
            }

            if (col.ValueKind == JsonValueKind.Object && col.TryGetProperty("name", out var nameEl))
            {
                var name = nameEl.GetString();
                if (!string.IsNullOrWhiteSpace(name)) columns.Add(name);
            }
        }

        return columns;
    }

    private static List<object?[]> BuildCompositeSample(IReadOnlyList<object?[]> allRows, IReadOnlyList<string> columns, int cap)
    {
        var top = allRows.Take(30).Select(SanitizeRow).ToList();
        var anomalies = allRows.Where(IsAnomalyRow).Take(30).Select(SanitizeRow).ToList();

        var seed = ComputeSeed(columns, allRows.Count);
        var rng = new Random(seed);
        var random = allRows.OrderBy(_ => rng.Next()).Take(30).Select(SanitizeRow).ToList();

        var numericIndex = DetectFirstNumericColumn(allRows);
        var extremes = new List<object?[]>();
        if (numericIndex >= 0)
        {
            var parsed = allRows.Select(r => new { Row = r, Value = TryToDecimal(r.ElementAtOrDefault(numericIndex)) })
                .Where(x => x.Value.HasValue)
                .OrderBy(x => x.Value!.Value)
                .ToList();
            extremes.AddRange(parsed.Take(15).Select(x => SanitizeRow(x.Row)));
            extremes.AddRange(parsed.TakeLast(15).Select(x => SanitizeRow(x.Row)));
        }

        var merged = new List<object?[]>();
        foreach (var row in top.Concat(anomalies).Concat(random).Concat(extremes))
        {
            if (merged.Count >= cap) break;
            if (!merged.Any(x => RowsEqual(x, row))) merged.Add(row);
        }

        if (merged.Count < cap)
        {
            foreach (var row in allRows.Select(SanitizeRow))
            {
                if (merged.Count >= cap) break;
                if (!merged.Any(x => RowsEqual(x, row))) merged.Add(row);
            }
        }

        return merged;
    }

    private static object BuildAggregateSummary(IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows, int rowCount)
    {
        var maxScan = Math.Min(2000, rows.Count);
        var scanned = rows.Take(maxScan).ToList();

        var nullRatios = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var minValues = new Dictionary<string, decimal?>();
        var maxValues = new Dictionary<string, decimal?>();
        var topCategories = new Dictionary<string, IReadOnlyList<object>>();
        var anomalyCounters = new Dictionary<string, int>
        {
            ["nullOnlyRows"] = scanned.Count(r => r.All(c => c == null)),
            ["longTextCells"] = scanned.Sum(r => r.Count(c => c is string s && s.Length > MaxCellChars)),
            ["duplicateRows"] = scanned.GroupBy(r => string.Join("|", r.Select(v => v?.ToString() ?? "<null>"))).Count(g => g.Count() > 1)
        };

        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var values = scanned.Select(r => r.ElementAtOrDefault(i)).ToList();
            var nulls = values.Count(v => v == null);
            nullRatios[col] = scanned.Count == 0 ? 0m : Math.Round((decimal)nulls / scanned.Count, 4);

            var decimals = values.Select(TryToDecimal).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            minValues[col] = decimals.Count == 0 ? null : decimals.Min();
            maxValues[col] = decimals.Count == 0 ? null : decimals.Max();

            var cats = values.Where(v => v != null)
                .Select(v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty)
                .Where(v => v.Length > 0)
                .GroupBy(v => v)
                .OrderByDescending(g => g.Count())
                .Take(3)
                .Select(g => new { value = Truncate(g.Key), count = g.Count() })
                .Cast<object>()
                .ToList();
            topCategories[col] = cats;
        }

        return new
        {
            rowCount,
            scannedRows = scanned.Count,
            columns,
            nullRatios,
            minValues,
            maxValues,
            topCategories,
            anomalyCounters
        };
    }

    private static bool IsAnomalyRow(object?[] row)
    {
        if (row.All(c => c == null)) return true;
        return row.Any(c => c is string s && s.Length > MaxCellChars);
    }

    private static int DetectFirstNumericColumn(IReadOnlyList<object?[]> rows)
    {
        if (rows.Count == 0) return -1;
        var width = rows.Max(r => r.Length);
        for (var i = 0; i < width; i++)
        {
            var any = rows.Select(r => r.ElementAtOrDefault(i)).Any(v => TryToDecimal(v).HasValue);
            if (any) return i;
        }

        return -1;
    }

    private static decimal? TryToDecimal(object? value)
    {
        if (value == null) return null;
        if (value is decimal d) return d;
        if (value is int i) return i;
        if (value is long l) return l;
        if (value is double db) return (decimal)db;
        if (decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return null;
    }

    private static int ComputeSeed(IReadOnlyList<string> columns, int rowCount)
    {
        unchecked
        {
            var hash = 17;
            hash = hash * 23 + rowCount;
            foreach (var c in columns) hash = hash * 23 + c.GetHashCode(StringComparison.OrdinalIgnoreCase);
            return hash;
        }
    }

    private static object?[] SanitizeRow(object?[] row)
        => row.Select(v => v is string s ? Truncate(s) : v).ToArray();

    private static string Truncate(string value)
        => value.Length <= MaxCellChars ? value : value[..MaxCellChars] + "…";

    private static bool RowsEqual(object?[] a, object?[] b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
        {
            if (!Equals(a[i]?.ToString(), b[i]?.ToString())) return false;
        }

        return true;
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using MindIxDb.Application.Orchestration;

public sealed class BuildChartHandler : IActionHandler
{
    private static readonly HashSet<string> AllowedChartTypes =
        new(StringComparer.OrdinalIgnoreCase) { "line", "bar", "pie", "area" };

    public string Type => "BuildChart";

    public Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct)
    {
        var sourceStepId = step.Args.GetProperty("sourceStepId").GetString();
        if (string.IsNullOrWhiteSpace(sourceStepId))
            throw new Exception("sourceStepId is required for BuildChart");

        if (!ctx.Results.TryGetValue(sourceStepId, out var source))
            throw new Exception($"source step '{sourceStepId}' not found");

        var sourceJson = source.Data switch
        {
            string s => s,
            JsonElement el => el.GetRawText(),
            _ => throw new Exception("BuildChart expects source data as JSON table payload")
        };

        using var doc = JsonDocument.Parse(sourceJson);
        var root = doc.RootElement;

        if (!root.TryGetProperty("columns", out var columnsEl))
            throw new Exception("ExecuteSql result missing 'columns'");

        if (!root.TryGetProperty("rows", out var rowsEl))
            throw new Exception("ExecuteSql result missing 'rows'");

        var columns = new List<string>();
        foreach (var col in columnsEl.EnumerateArray())
        {
            if (col.ValueKind == JsonValueKind.String)
            {
                var name = col.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                    columns.Add(name);
                continue;
            }

            if (col.ValueKind == JsonValueKind.Object && col.TryGetProperty("name", out var nameEl))
            {
                var name = nameEl.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                    columns.Add(name);
            }
        }

        if (columns.Count == 0)
            throw new Exception("ExecuteSql result has no usable column names");

        var rows = JsonSerializer.Deserialize<List<object?[]>>(rowsEl.GetRawText()) ?? new List<object?[]>();

        var chartType = step.Args.TryGetProperty("chartType", out var ctEl) ? ctEl.GetString() : null;
        chartType = string.IsNullOrWhiteSpace(chartType) ? "line" : chartType!;
        if (!AllowedChartTypes.Contains(chartType))
            throw new Exception($"Unsupported chartType '{chartType}'");

        if (!step.Args.TryGetProperty("encoding", out var encodingEl))
            throw new Exception("encoding is required for BuildChart");

        var x = encodingEl.GetProperty("x").GetString();
        if (string.IsNullOrWhiteSpace(x))
            throw new Exception("encoding.x is required for BuildChart");

        var y = encodingEl.TryGetProperty("y", out var yEl)
            ? yEl.EnumerateArray().Select(v => v.GetString()).Where(v => !string.IsNullOrWhiteSpace(v)).ToArray()!
            : Array.Empty<string>();
        if (y.Length == 0)
            throw new Exception("encoding.y is required for BuildChart");

        var series = encodingEl.TryGetProperty("series", out var seriesEl) ? seriesEl.GetString() : null;

        var options = step.Args.TryGetProperty("options", out var optionsEl)
            ? JsonSerializer.Deserialize<object>(optionsEl.GetRawText())
            : null;

        var columnSet = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);
        if (!columnSet.Contains(x))
            throw new Exception($"encoding.x '{x}' not found in dataset columns");
        foreach (var yCol in y)
            if (!columnSet.Contains(yCol))
                throw new Exception($"encoding.y '{yCol}' not found in dataset columns");
        if (!string.IsNullOrWhiteSpace(series) && !columnSet.Contains(series))
            throw new Exception($"encoding.series '{series}' not found in dataset columns");

        var spec = new ChartSpec
        {
            Library = "echarts",
            ChartType = chartType,
            Dataset = new ChartDataset
            {
                Columns = columns,
                Rows = rows
            },
            Encoding = new ChartEncoding
            {
                X = x,
                Y = y,
                Series = series
            },
            Options = options
        };

        return Task.FromResult(new StepResult(step.Id, Type, Data: spec));
    }
}

public sealed class ChartSpec
{
    [JsonPropertyName("library")]
    public string Library { get; init; } = "echarts";

    [JsonPropertyName("chartType")]
    public string ChartType { get; init; } = "line";

    [JsonPropertyName("dataset")]
    public ChartDataset Dataset { get; init; } = new();

    [JsonPropertyName("encoding")]
    public ChartEncoding Encoding { get; init; } = new();

    [JsonPropertyName("options")]
    public object? Options { get; init; }
}

public sealed class ChartDataset
{
    [JsonPropertyName("columns")]
    public List<string> Columns { get; init; } = new();

    [JsonPropertyName("rows")]
    public List<object?[]> Rows { get; init; } = new();
}

public sealed class ChartEncoding
{
    [JsonPropertyName("x")]
    public string X { get; init; } = string.Empty;

    [JsonPropertyName("y")]
    public string[] Y { get; init; } = Array.Empty<string>();

    [JsonPropertyName("series")]
    public string? Series { get; init; }
}

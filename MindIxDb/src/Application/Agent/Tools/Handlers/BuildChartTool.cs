using System.Text.Json;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Построение графика по результату предыдущего execute_sql.
///
/// Логика перенесена из BuildChartHandler без изменений формата — фронт уже умеет
/// его рисовать. Отличие одно: источник данных берётся не из ctx.Results (которого
/// в history-driven модели нет), а по CallId вызова execute_sql.
/// </summary>
public sealed class BuildChartTool : IAgentTool
{
    private static readonly HashSet<string> AllowedChartTypes =
        new(StringComparer.OrdinalIgnoreCase) { "line", "bar", "pie", "area" };

    private readonly TurnArtifactStore _artifacts;

    public BuildChartTool(TurnArtifactStore artifacts) => _artifacts = artifacts;

    public ToolSpec Spec { get; } = new(
        "build_chart",
        "Строит график по результату ранее выполненного execute_sql. " +
        "sourceCallId — идентификатор того вызова execute_sql, чьи данные нужно отрисовать.",
        """
        {
          "type": "object",
          "properties": {
            "sourceCallId": {
              "type": "string",
              "description": "Идентификатор вызова execute_sql, давшего данные."
            },
            "chartType": {
              "type": "string",
              "enum": ["line", "bar", "pie", "area"],
              "description": "Тип графика. По умолчанию line."
            },
            "encoding": {
              "type": "object",
              "properties": {
                "x": { "type": "string", "description": "Колонка для оси X." },
                "y": {
                  "type": "array",
                  "items": { "type": "string" },
                  "description": "Колонки для оси Y."
                },
                "series": { "type": "string", "description": "Колонка для разбиения на серии." }
              },
              "required": ["x", "y"]
            }
          },
          "required": ["sourceCallId", "encoding"],
          "additionalProperties": false
        }
        """);

    public Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var sourceCallId = ToolArguments.RequireString(args, "sourceCallId");

        if (!_artifacts.TryGetTable(sourceCallId, out var tableJson))
        {
            var known = _artifacts.KnownCallIds;
            var hint = known.Count == 0
                ? "в этом ходе ещё не было ни одного execute_sql"
                : $"доступны: {string.Join(", ", known)}";

            return Task.FromResult(ToolOutcome.Fail($"результат вызова '{sourceCallId}' не найден — {hint}"));
        }

        using var document = JsonDocument.Parse(tableJson);
        var root = document.RootElement;

        if (!root.TryGetProperty("columns", out var columnsElement))
            return Task.FromResult(ToolOutcome.Fail("в результате запроса нет 'columns'"));

        if (!root.TryGetProperty("rows", out var rowsElement))
            return Task.FromResult(ToolOutcome.Fail("в результате запроса нет 'rows'"));

        var columns = ReadColumnNames(columnsElement);
        if (columns.Count == 0)
            return Task.FromResult(ToolOutcome.Fail("в результате запроса нет пригодных имён колонок"));

        var chartType = ToolArguments.OptionalString(args, "chartType") ?? "line";
        if (!AllowedChartTypes.Contains(chartType))
            return Task.FromResult(ToolOutcome.Fail($"неподдерживаемый chartType '{chartType}'"));

        if (!args.TryGetProperty("encoding", out var encoding) || encoding.ValueKind != JsonValueKind.Object)
            return Task.FromResult(ToolOutcome.Fail("обязательный аргумент 'encoding' отсутствует"));

        var x = ToolArguments.OptionalString(encoding, "x");
        if (string.IsNullOrWhiteSpace(x))
            return Task.FromResult(ToolOutcome.Fail("обязательный аргумент 'encoding.x' отсутствует"));

        var y = encoding.TryGetProperty("y", out var yElement) && yElement.ValueKind == JsonValueKind.Array
            ? yElement.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToArray()
            : Array.Empty<string>();

        if (y.Length == 0)
            return Task.FromResult(ToolOutcome.Fail("обязательный аргумент 'encoding.y' пуст"));

        var series = ToolArguments.OptionalString(encoding, "series");

        var columnSet = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);

        if (!columnSet.Contains(x))
            return Task.FromResult(ToolOutcome.Fail($"колонка '{x}' отсутствует в результате запроса"));

        foreach (var column in y)
        {
            if (!columnSet.Contains(column))
                return Task.FromResult(ToolOutcome.Fail($"колонка '{column}' отсутствует в результате запроса"));
        }

        if (!string.IsNullOrWhiteSpace(series) && !columnSet.Contains(series))
            return Task.FromResult(ToolOutcome.Fail($"колонка '{series}' отсутствует в результате запроса"));

        var rows = JsonSerializer.Deserialize<List<object?[]>>(rowsElement.GetRawText()) ?? new List<object?[]>();

        var spec = new ChartSpec
        {
            Library = "echarts",
            ChartType = chartType,
            Dataset = new ChartDataset { Columns = columns, Rows = rows },
            Encoding = new ChartEncoding { X = x, Y = y, Series = series }
        };

        var summary = $"График построен: {chartType}, X={x}, Y=[{string.Join(", ", y)}], строк {rows.Count}.";

        return Task.FromResult(new ToolOutcome(
            ModelVisibleContent: summary,
            Success: true,
            Artifact: spec,
            ArtifactKind: "Chart",
            Title: summary));
    }

    /// <summary>Колонки приходят и как массив строк, и как объекты {name,type} — поддерживаем оба.</summary>
    private static List<string> ReadColumnNames(JsonElement columns)
    {
        var names = new List<string>();

        foreach (var column in columns.EnumerateArray())
        {
            var name = column.ValueKind switch
            {
                JsonValueKind.String => column.GetString(),
                JsonValueKind.Object when column.TryGetProperty("name", out var nameElement) => nameElement.GetString(),
                _ => null
            };

            if (!string.IsNullOrWhiteSpace(name))
                names.Add(name);
        }

        return names;
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Построение графика по результату предыдущего execute_sql.
///
/// Логика перенесена из BuildChartHandler без изменений формата — фронт уже умеет
/// его рисовать. Отличие одно: источник данных берётся не из ctx.Results (которого
/// в history-driven модели нет), а по CallId вызова execute_sql.
///
/// Источников данных два, сознательно. TurnArtifactStore — быстрый путь для «график
/// по только что выполненному запросу», живёт один ход и не бьёт по базе. Но модель
/// видит вызовы execute_sql из ВСЕЙ истории чата, включая прошлые сообщения, и вправе
/// сослаться на любой из них — а TurnArtifactStore к тому моменту уже уничтожен вместе
/// со своим DI-скоупом. Поэтому вторым шагом идёт TableResult: туда полный результат
/// каждого execute_sql кладёт SignalRAgentEventSink, и эта запись переживает ход.
/// </summary>
public sealed class BuildChartTool : IAgentTool
{
    private static readonly HashSet<string> AllowedChartTypes =
        new(StringComparer.OrdinalIgnoreCase) { "line", "bar", "pie", "area" };

    private const int StepIdMaxLength = 64;

    private readonly TurnArtifactStore _artifacts;
    private readonly AppDbContext _db;

    public BuildChartTool(TurnArtifactStore artifacts, AppDbContext db)
    {
        _artifacts = artifacts;
        _db = db;
    }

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

    public async Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var sourceCallId = ToolArguments.RequireString(args, "sourceCallId");
        var context = invocation.Context;

        var tableJson = _artifacts.TryGetTable(sourceCallId, out var inTurn)
            ? inTurn
            : await LoadFromPreviousTurnAsync(sourceCallId, context.ChatId, ct);

        if (tableJson is null)
        {
            var known = _artifacts.KnownCallIds;
            var hint = known.Count == 0
                ? "в этом ходе ещё не было ни одного execute_sql"
                : $"в этом ходе доступны: {string.Join(", ", known)}";

            return ToolOutcome.Fail(
                $"результат вызова '{sourceCallId}' не найден ни в этом ходе, ни в прошлых сообщениях чата — {hint}");
        }

        using var document = JsonDocument.Parse(tableJson);
        var root = document.RootElement;

        if (!root.TryGetProperty("columns", out var columnsElement))
            return ToolOutcome.Fail("в результате запроса нет 'columns'");

        if (!root.TryGetProperty("rows", out var rowsElement))
            return ToolOutcome.Fail("в результате запроса нет 'rows'");

        var columns = ReadColumnNames(columnsElement);
        if (columns.Count == 0)
            return ToolOutcome.Fail("в результате запроса нет пригодных имён колонок");

        var chartType = ToolArguments.OptionalString(args, "chartType") ?? "line";
        if (!AllowedChartTypes.Contains(chartType))
            return ToolOutcome.Fail($"неподдерживаемый chartType '{chartType}'");

        if (!args.TryGetProperty("encoding", out var encoding) || encoding.ValueKind != JsonValueKind.Object)
            return ToolOutcome.Fail("обязательный аргумент 'encoding' отсутствует");

        var x = ToolArguments.OptionalString(encoding, "x");
        if (string.IsNullOrWhiteSpace(x))
            return ToolOutcome.Fail("обязательный аргумент 'encoding.x' отсутствует");

        var y = encoding.TryGetProperty("y", out var yElement) && yElement.ValueKind == JsonValueKind.Array
            ? yElement.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToArray()
            : Array.Empty<string>();

        if (y.Length == 0)
            return ToolOutcome.Fail("обязательный аргумент 'encoding.y' пуст");

        var series = ToolArguments.OptionalString(encoding, "series");

        var columnSet = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);

        if (!columnSet.Contains(x))
            return ToolOutcome.Fail($"колонка '{x}' отсутствует в результате запроса");

        foreach (var column in y)
        {
            if (!columnSet.Contains(column))
                return ToolOutcome.Fail($"колонка '{column}' отсутствует в результате запроса");
        }

        if (!string.IsNullOrWhiteSpace(series) && !columnSet.Contains(series))
            return ToolOutcome.Fail($"колонка '{series}' отсутствует в результате запроса");

        var rows = JsonSerializer.Deserialize<List<object?[]>>(rowsElement.GetRawText()) ?? new List<object?[]>();

        var spec = new ChartSpec
        {
            Library = "echarts",
            ChartType = chartType,
            Dataset = new ChartDataset { Columns = columns, Rows = rows },
            Encoding = new ChartEncoding { X = x, Y = y, Series = series }
        };

        var summary = $"График построен: {chartType}, X={x}, Y=[{string.Join(", ", y)}], строк {rows.Count}.";

        return new ToolOutcome(
            ModelVisibleContent: summary,
            Success: true,
            Artifact: spec,
            ArtifactKind: "Chart",
            Title: summary);
    }

    /// <summary>
    /// Резервный источник данных: полный результат execute_sql, сохранённый
    /// SignalRAgentEventSink в TableResult при эмите ItemCompletedEvent. Ключ —
    /// (ChatId, StepId), где StepId — тот же CallId, обрезанный до 64 символов
    /// той же функцией, что и при сохранении, иначе поиск не совпадёт.
    /// </summary>
    private async Task<string?> LoadFromPreviousTurnAsync(string sourceCallId, long chatId, CancellationToken ct)
    {
        var stepId = Shorten(sourceCallId, StepIdMaxLength);

        var result = await _db.TableResults
            .AsNoTracking()
            .Where(row => row.ChatId == chatId && row.StepId == stepId)
            .OrderByDescending(row => row.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return result is null ? null : $$"""{"columns":{{result.ColumnsJson}},"rows":{{result.RowsJson}}}""";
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

    private static string Shorten(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}

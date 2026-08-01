using System.Text.Json;
using MindIxDb.Application.Interfaces;
using MindIxDb.Shared.Utils;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Выполнение SELECT по целевой базе.
///
/// Здесь происходит главное разделение всей архитектуры: модель получает превью
/// на несколько строк, а полный результат уходит в UI артефактом. Без этого один
/// запрос на 10 000 строк оседает в истории навсегда и едет в модель на каждой
/// последующей итерации.
/// </summary>
public sealed class ExecuteSqlTool : IAgentTool
{
    private readonly ISqlExecutor _executor;
    private readonly TurnArtifactStore _artifacts;

    public ExecuteSqlTool(ISqlExecutor executor, TurnArtifactStore artifacts)
    {
        _executor = executor;
        _artifacts = artifacts;
    }

    public ToolSpec Spec { get; } = new(
        "execute_sql",
        "Выполняет SELECT-запрос к базе данных пользователя и возвращает превью результата. " +
        "Разрешены только SELECT и WITH; LIMIT добавляется автоматически. " +
        "Полная таблица показывается пользователю целиком, тебе возвращаются первые строки.",
        """
        {
          "type": "object",
          "properties": {
            "sql": {
              "type": "string",
              "description": "SQL-запрос. Только SELECT или WITH, одно выражение."
            },
            "rowLimit": {
              "type": "integer",
              "description": "Максимум строк из базы. По умолчанию 200."
            }
          },
          "required": ["sql"],
          "additionalProperties": false
        }
        """);

    public async Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var sql = ToolArguments.RequireString(args, "sql");
        var context = invocation.Context;
        var rowLimit = ToolArguments.OptionalInt(args, "rowLimit", context.DefaultRowLimit);

        // SqlGuard бросает при нарушении — ToolRegistry превратит это в Fail,
        // и модель увидит причину отказа вместо падения хода.
        var safeSql = SqlGuard.EnsureSelectWithLimit(sql, rowLimit);

        var tableJson = await _executor.ExecuteAsync(context.DatabaseId, safeSql);

        _artifacts.StoreTable(invocation.CallId, tableJson);

        var preview = TableDataCompactor.CompactForAi(tableJson, context.ModelVisibleRowLimit);
        var previewJson = JsonSerializer.Serialize(preview);

        return new ToolOutcome(
            ModelVisibleContent: previewJson,
            Success: true,
            Truncated: IsTruncated(preview),
            Artifact: tableJson,
            ArtifactKind: "Table",
            Title: BuildTitle(safeSql));
    }

    private static bool IsTruncated(object? preview)
    {
        if (preview is null)
            return false;

        var element = JsonSerializer.SerializeToElement(preview);

        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty("truncated", out var truncated) &&
               truncated.ValueKind == JsonValueKind.True;
    }

    private static string BuildTitle(string sql)
    {
        var singleLine = string.Join(' ', sql.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()));

        return singleLine.Length <= 80 ? singleLine : singleLine[..80] + "…";
    }
}

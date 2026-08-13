using System.Text.Json;
using MindIxDb.Application.Interfaces;
using MindIxDb.Shared.Utils;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Несколько живых строк таблицы — чтобы увидеть форму данных: форматы дат,
/// реальные значения enum-полей, наличие NULL. Схема этого не показывает.
/// </summary>
public sealed class SampleRowsTool : IAgentTool
{
    private const int MaxRows = 20;
    private const int DefaultRows = 5;

    private readonly ISqlExecutor _executor;
    private readonly ISchemaCatalog _catalog;

    public SampleRowsTool(ISqlExecutor executor, ISchemaCatalog catalog)
    {
        _executor = executor;
        _catalog = catalog;
    }

    public ToolSpec Spec { get; } = new(
        "sample_rows",
        "Показывает несколько реальных строк таблицы, чтобы понять формат данных " +
        "(как записаны даты, какие значения принимают текстовые поля, где бывает NULL).",
        """
        {
          "type": "object",
          "properties": {
            "table": {
              "type": "string",
              "description": "Имя таблицы из каталога."
            },
            "n": {
              "type": "integer",
              "description": "Сколько строк показать, от 1 до 20. По умолчанию 5."
            }
          },
          "required": ["table"],
          "additionalProperties": false
        }
        """);

    public async Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var table = ToolArguments.RequireString(args, "table");
        var rows = Math.Clamp(ToolArguments.OptionalInt(args, "n", DefaultRows), 1, MaxRows);
        var context = invocation.Context;

        // Имя таблицы подставляется в SQL, поэтому берём его не из аргументов модели,
        // а из каталога: так подстановка ограничена заведомо существующими именами.
        var known = await _catalog.DescribeTablesAsync(
            context.ProjectId,
            context.DatabaseId,
            context.UserId,
            new[] { table },
            ct);

        if (known.Count == 0)
            return ToolOutcome.Fail($"таблица '{table}' не найдена в каталоге");

        var safeSql = SqlGuard.EnsureSelectWithLimit($"SELECT * FROM \"{known[0].Name}\"", rows);
        var tableJson = await _executor.ExecuteAsync(context.DatabaseId, safeSql);

        var preview = TableDataCompactor.CompactForAi(tableJson, rows);

        return ToolOutcome.Ok(JsonSerializer.Serialize(preview)) with
        {
            Title = $"Примеры строк: {known[0].Name}"
        };
    }
}

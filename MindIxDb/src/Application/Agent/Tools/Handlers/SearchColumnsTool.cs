using System.Text;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Поиск колонки по подстроке в имени, отображаемом имени или описании.
/// Закрывает вопрос «в какой таблице лежит сумма», не заставляя описывать все таблицы подряд.
/// </summary>
public sealed class SearchColumnsTool : IAgentTool
{
    private readonly ISchemaCatalog _catalog;

    public SearchColumnsTool(ISchemaCatalog catalog) => _catalog = catalog;

    public ToolSpec Spec { get; } = new(
        "search_columns",
        "Ищет колонки по подстроке в имени, отображаемом имени или описании — по всем таблицам сразу. " +
        "Используй, когда не знаешь, в какой таблице лежит нужное поле.",
        """
        {
          "type": "object",
          "properties": {
            "term": {
              "type": "string",
              "description": "Искомая подстрока, например 'выручка' или 'amount'."
            }
          },
          "required": ["term"],
          "additionalProperties": false
        }
        """);

    public async Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var term = ToolArguments.RequireString(args, "term");
        var context = invocation.Context;

        var matches = await _catalog.SearchColumnsAsync(
            context.ProjectId,
            context.DatabaseId,
            context.UserId,
            term,
            ct);

        if (matches.Count == 0)
            return ToolOutcome.Ok($"По запросу '{term}' колонок не найдено.");

        var builder = new StringBuilder();

        foreach (var match in matches)
        {
            builder.Append(match.Table).Append('.').Append(match.Column)
                .Append(" [").Append(match.Type).Append(']');

            if (!string.IsNullOrWhiteSpace(match.DisplayName))
                builder.Append(" (").Append(match.DisplayName).Append(')');

            if (!string.IsNullOrWhiteSpace(match.Description))
                builder.Append(" — ").Append(match.Description);

            builder.AppendLine();
        }

        return ToolOutcome.Ok(builder.ToString()) with { Title = $"Поиск колонок: {term}" };
    }
}

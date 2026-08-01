using System.Text;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Детали по таблицам: колонки, типы, PK/FK, описания.
///
/// Принимает МАССИВ имён намеренно. Один вызов на пять таблиц вместо пяти вызовов —
/// это разница в четыре итерации агента, а каждая итерация есть полный запрос к модели.
/// </summary>
public sealed class DescribeTablesTool : IAgentTool
{
    private readonly ISchemaCatalog _catalog;

    public DescribeTablesTool(ISchemaCatalog catalog) => _catalog = catalog;

    public ToolSpec Spec { get; } = new(
        "describe_tables",
        "Возвращает колонки указанных таблиц: имя, тип, первичный и внешние ключи, описания. " +
        "Передавай СРАЗУ ВСЕ нужные таблицы одним вызовом, а не по одной.",
        """
        {
          "type": "object",
          "properties": {
            "names": {
              "type": "array",
              "items": { "type": "string" },
              "description": "Имена таблиц из каталога."
            }
          },
          "required": ["names"],
          "additionalProperties": false
        }
        """);

    public async Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var names = ToolArguments.RequireStringArray(args, "names");
        var context = invocation.Context;

        var tables = await _catalog.DescribeTablesAsync(
            context.ProjectId,
            context.DatabaseId,
            context.UserId,
            names,
            ct);

        if (tables.Count == 0)
            return ToolOutcome.Fail($"таблицы не найдены: {string.Join(", ", names)}");

        var found = tables.Select(table => table.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = names.Where(name => !found.Contains(name)).ToList();

        var text = new StringBuilder(Render(tables));

        // Про ненайденное сообщаем прямо, иначе модель решит, что таблицы нет вовсе.
        if (missing.Count > 0)
            text.AppendLine().Append("Не найдены в каталоге: ").Append(string.Join(", ", missing));

        return ToolOutcome.Ok(text.ToString()) with { Title = $"Схема: {string.Join(", ", found)}" };
    }

    /// <summary>Формат совпадает с прежним PromptBuilder.BuildSchemaDescriptionFromTable.</summary>
    private static string Render(IReadOnlyList<TableSchemaForPromptDto> tables)
    {
        var builder = new StringBuilder();

        foreach (var table in tables)
        {
            builder.Append(table.Name);

            if (!string.IsNullOrWhiteSpace(table.DisplayName))
                builder.Append(" (").Append(table.DisplayName).Append(')');

            if (!string.IsNullOrWhiteSpace(table.Description))
                builder.Append(": ").Append(table.Description);

            builder.AppendLine();

            var columns = table.Columns
                .OrderByDescending(column => column.IsPrimaryKey)
                .ThenByDescending(column => column.IsForeignKey)
                .ThenBy(column => column.Name);

            foreach (var column in columns)
            {
                var attributes = new List<string>();

                if (column.IsPrimaryKey)
                    attributes.Add("PK");

                if (column.IsForeignKey)
                {
                    attributes.Add(column.ReferenceTableName is not null
                        ? $"FK -> {column.ReferenceTableName}.{column.ReferenceColumnName}"
                        : "FK");
                }

                if (!string.IsNullOrWhiteSpace(column.Type))
                    attributes.Add(column.Type);

                builder.Append("  - ").Append(column.Name);

                if (!string.IsNullOrWhiteSpace(column.DisplayName))
                    builder.Append(" (").Append(column.DisplayName).Append(')');

                builder.Append(" [").Append(string.Join(", ", attributes)).Append(']');

                if (!string.IsNullOrWhiteSpace(column.Description))
                    builder.Append(": ").Append(column.Description);

                builder.AppendLine();
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }
}

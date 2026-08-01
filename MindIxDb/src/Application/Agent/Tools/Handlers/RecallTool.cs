using System.Text;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Долговременная память проекта: определения метрик, известные связи таблиц,
/// оговорки, предпочтения пользователя — накопленные в прошлых чатах.
///
/// Сделано тулом, а не автоматической подстановкой в промпт: тянуть по 30 записей
/// в каждый запрос вслепую дорого, а модель сама знает, когда ей нужен контекст.
/// </summary>
public sealed class RecallTool : IAgentTool
{
    private const int Limit = 12;

    private readonly IAnalyticalMemoryService _memory;

    public RecallTool(IAnalyticalMemoryService memory) => _memory = memory;

    public ToolSpec Spec { get; } = new(
        "recall",
        "Достаёт из долговременной памяти проекта ранее сохранённые факты: определения метрик, " +
        "связи между таблицами, оговорки и предпочтения пользователя. " +
        "Вызывай, когда вопрос опирается на бизнес-термин, который нужно трактовать однозначно.",
        """
        {
          "type": "object",
          "properties": {
            "query": {
              "type": "string",
              "description": "О чём нужен контекст, например 'как считается выручка'."
            }
          },
          "required": ["query"],
          "additionalProperties": false
        }
        """);

    public async Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var query = ToolArguments.RequireString(args, "query");
        var context = invocation.Context;

        var items = await _memory.GetRelevantMemoryAsync(
            new AnalyticalMemoryQuery(
                context.ProjectId,
                context.DatabaseId,
                context.UserId,
                context.ChatId,
                query,
                AnalyticalMemoryCategories.PlanningDefaults,
                Limit),
            ct);

        if (items.Count == 0)
            return ToolOutcome.Ok($"В памяти проекта нет записей по запросу '{query}'.");

        var builder = new StringBuilder();

        foreach (var item in items)
        {
            builder.Append('[').Append(item.Category).Append("] ")
                .Append(item.Key).Append(": ").Append(item.Content);

            // Статус важен: Proposed — это гипотеза, а не установленный факт.
            builder.Append(" (").Append(item.ValidationStatus).Append(')').AppendLine();
        }

        return ToolOutcome.Ok(builder.ToString()) with { Title = $"Память проекта: {query}" };
    }
}

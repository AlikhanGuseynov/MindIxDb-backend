using mindixdb.Infrastructure.DbContexts;
using MindixDb.Domain.Entities;

namespace MindIxDb.Application.Agent.Tools.Handlers;

/// <summary>
/// Запись в долговременную память проекта.
///
/// Пишет ТОЛЬКО со статусом Proposed. Соблазн разрешить модели утверждать факты
/// напрямую велик, но в аналитике одна неверная запись отравляет все последующие
/// ответы — незаметно и надолго. Существующий контур валидации не обходим:
/// модель предлагает, подтверждает человек или отдельный процесс.
/// </summary>
public sealed class RememberTool : IAgentTool
{
    private readonly AppDbContext _db;

    public RememberTool(AppDbContext db) => _db = db;

    public ToolSpec Spec { get; } = new(
        "remember",
        "Сохраняет факт в долговременную память проекта: определение метрики, связь таблиц, " +
        "оговорку или предпочтение пользователя. Запись создаётся как предложение и требует " +
        "подтверждения, поэтому сохраняй только устойчивые правила, а не результаты конкретного запроса.",
        """
        {
          "type": "object",
          "properties": {
            "category": {
              "type": "string",
              "enum": ["canonical_metric", "known_join", "business_entity", "caveat", "user_preference"],
              "description": "Тип факта."
            },
            "key": {
              "type": "string",
              "description": "Краткий ключ, например 'выручка'."
            },
            "content": {
              "type": "string",
              "description": "Формулировка факта целиком."
            }
          },
          "required": ["category", "key", "content"],
          "additionalProperties": false
        }
        """);

    public async Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var args = ToolArguments.Parse(invocation.ArgumentsJson);
        var category = ToolArguments.RequireString(args, "category");
        var key = ToolArguments.RequireString(args, "key");
        var content = ToolArguments.RequireString(args, "content");
        var context = invocation.Context;

        var item = new AnalyticalMemoryItem
        {
            Scope = "Project",
            ProjectId = context.ProjectId,
            DatabaseId = context.DatabaseId,
            UserId = context.UserId,
            ChatId = context.ChatId,
            Category = category,
            Key = key,
            Content = content,
            SourceType = "Agent",
            SourceReference = invocation.CallId,
            ValidationStatus = AnalyticalMemoryValidationStatuses.Proposed,
            ConfidenceLevel = "Low",
            CreatedByUserId = context.UserId
        };

        _db.AnalyticalMemoryItems.Add(item);
        await _db.SaveChangesAsync(ct);

        return ToolOutcome.Ok($"Записано в память проекта как предложение: [{category}] {key}.") with
        {
            Title = $"Запомнено: {key}"
        };
    }
}

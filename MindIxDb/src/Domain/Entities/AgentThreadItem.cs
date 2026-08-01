namespace MindixDb.Domain.Entities;

/// <summary>
/// Один элемент линейной истории агента — то, что видит модель.
///
/// Намеренно отдельно от Message / MessageStep / MessagePart: те описывают, что
/// показать пользователю, и хранят полные результаты. Здесь лежит то, что уходит
/// в модель, — с обрезанными выводами тулов. Попытка обслужить оба представления
/// одной сущностью упирается в это противоречие; ровно на нём споткнулся ChatSummary.
/// </summary>
public class AgentThreadItem
{
    /// <summary>Совпадает с ThreadItem.Id, поэтому сохранение — синхронизация, а не вставка вслепую.</summary>
    public string Id { get; set; } = default!;

    public long ChatId { get; set; }

    public Chat Chat { get; set; } = default!;

    /// <summary>Сообщение, в рамках которого элемент появился.</summary>
    public Guid? MessageId { get; set; }

    /// <summary>
    /// Позиция в истории чата. Пересчитывается при каждом сохранении, поскольку
    /// компакция вырезает начало истории и сдвигает всё остальное.
    /// Индекс по (ChatId, Order) намеренно НЕ уникальный: при сдвиге уникальный
    /// нарушался бы в промежуточном состоянии внутри одной транзакции.
    /// </summary>
    public int Order { get; set; }

    /// <summary>User | Assistant | ToolCall | ToolResult | Compaction</summary>
    public string Kind { get; set; } = default!;

    /// <summary>Связывает ToolCall с его ToolResult. Пара обязана оставаться целой.</summary>
    public string? CallId { get; set; }

    public string? ToolName { get; set; }

    public string Content { get; set; } = string.Empty;

    public bool? Success { get; set; }

    public bool Truncated { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class AgentThreadItemKinds
{
    public const string User = "User";
    public const string Assistant = "Assistant";
    public const string ToolCall = "ToolCall";
    public const string ToolResult = "ToolResult";
    public const string Compaction = "Compaction";
}

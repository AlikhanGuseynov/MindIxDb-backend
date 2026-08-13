namespace MindIxDb.Application.Agent.Protocol;

/// <summary>
/// Элемент линейной истории треда.
///
/// Это единственный источник состояния агента: всё, что модель знает о ходе
/// работы, лежит здесь и нигде больше. Никаких параллельных коллекций
/// (Investigation / Results / PlanHistory) — они и были заменой истории.
/// </summary>
public abstract record ThreadItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("n");

    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>Сообщение пользователя. Служит границей хода при компакции.</summary>
public sealed record UserMessageItem(string Text) : ThreadItem;

/// <summary>Текстовый ответ модели.</summary>
public sealed record AssistantMessageItem(string Text) : ThreadItem;

/// <summary>
/// Запрос модели на вызов тула. Всегда должен иметь парный
/// <see cref="ToolResultItem"/> с тем же <see cref="CallId"/> — компакция обязана
/// сохранять пары целиком, иначе модель видит осиротевший вызов и галлюцинирует.
/// </summary>
public sealed record ToolCallItem(string CallId, string ToolName, string ArgumentsJson) : ThreadItem;

/// <summary>
/// Результат вызова тула в том виде, в котором его видит модель.
/// Всегда уже обрезанный: полные данные живут в артефакте и уходят в UI.
/// </summary>
public sealed record ToolResultItem(
    string CallId,
    string ToolName,
    string Content,
    bool Success,
    bool Truncated = false) : ThreadItem;

/// <summary>
/// Результат компакции: заменяет собой вырезанный отрезок истории.
/// Хранится в БД как ChatSummary, но семантика другая — не «пересказ последних N»,
/// а точка передачи смены.
/// </summary>
public sealed record CompactionItem(string Summary) : ThreadItem;

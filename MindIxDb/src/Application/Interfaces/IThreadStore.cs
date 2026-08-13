using MindIxDb.Application.Agent.Context;

namespace MindIxDb.Application.Interfaces;

/// <summary>
/// Загрузка и сохранение истории треда между сообщениями чата.
/// Аналог rollout в Codex: чат можно открыть через месяц, и агент увидит всё,
/// что делал раньше.
/// </summary>
public interface IThreadStore
{
    Task<ConversationHistory> LoadAsync(long chatId, CancellationToken ct = default);

    /// <summary>
    /// Приводит сохранённую историю к текущему состоянию: новые элементы вставляет,
    /// удалённые компакцией — убирает, порядок пересчитывает.
    /// Не «дописать в конец», потому что компакция меняет начало истории.
    /// </summary>
    Task SaveAsync(long chatId, Guid messageId, ConversationHistory history, CancellationToken ct = default);
}

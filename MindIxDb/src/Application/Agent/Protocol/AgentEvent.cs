namespace MindIxDb.Application.Agent.Protocol;

/// <summary>
/// Событие, уходящее наружу по ходу выполнения. Транспорт — SignalR,
/// но сам цикл о нём не знает: он публикует события в <c>IAgentEventSink</c>.
///
/// Ключевое отличие от прежней модели: события описывают то, что происходит
/// сейчас, а не то, что было запланировано заранее. Список шагов растёт по ходу.
/// </summary>
public abstract record AgentEvent
{
    public required long ChatId { get; init; }

    public required Guid MessageId { get; init; }
}

/// <summary>Ход начался. Аналог TurnStarted в Codex.</summary>
public sealed record TurnStartedEvent : AgentEvent;

/// <summary>
/// Начался новый элемент — вызов тула или текстовый ответ.
/// Ложится в MessageStep со статусом Running.
/// </summary>
public sealed record ItemStartedEvent : AgentEvent
{
    public required string ItemId { get; init; }

    public required string Kind { get; init; }

    public string? Title { get; init; }
}

/// <summary>Кусок текста от модели по мере стриминга.</summary>
public sealed record ItemDeltaEvent : AgentEvent
{
    public required string ItemId { get; init; }

    public required string TextDelta { get; init; }
}

/// <summary>
/// Элемент завершён. <see cref="ArtifactJson"/> — то, что уходит в UI целиком
/// (таблица, спека графика); модель при этом видела только превью.
/// </summary>
public sealed record ItemCompletedEvent : AgentEvent
{
    public required string ItemId { get; init; }

    public required bool Success { get; init; }

    public string? Text { get; init; }

    public string? ArtifactKind { get; init; }

    public string? ArtifactJson { get; init; }

    public string? Error { get; init; }
}

/// <summary>История переросла окно — часть свёрнута в сводку.</summary>
public sealed record CompactionAppliedEvent : AgentEvent
{
    public required int ItemsCompacted { get; init; }
}

/// <summary>Ход завершён успешно.</summary>
public sealed record TurnCompletedEvent : AgentEvent
{
    public required string FinalAnswer { get; init; }

    public required int Iterations { get; init; }
}

/// <summary>Ход прерван ошибкой или исчерпанием лимита итераций.</summary>
public sealed record TurnFailedEvent : AgentEvent
{
    public required string Error { get; init; }

    public string? StopReason { get; init; }
}

/// <summary>
/// Приёмник событий. Реализация на SignalR живёт в Api и мапит эти события
/// на существующие клиентские методы (stepStarted / messagePartAdded / …),
/// поэтому фронт менять не нужно.
/// </summary>
public interface IAgentEventSink
{
    Task EmitAsync(AgentEvent agentEvent, CancellationToken ct = default);
}

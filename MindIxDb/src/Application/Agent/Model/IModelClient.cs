using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;

namespace MindIxDb.Application.Agent.Model;

/// <summary>
/// Клиент модели. Заменяет IAiProvider.GenerateAnswerAsync(string) -> string,
/// который физически не мог выразить ни историю, ни тулы, ни стриминг.
///
/// Протокол — Chat Completions: на нём говорят OpenAI, DeepSeek и Gemini через
/// compat-слой, с нативными tool calls. Смена провайдера остаётся вопросом
/// конфигурации, как и было в AiProviderFactory.
/// </summary>
public interface IModelClient
{
    IAsyncEnumerable<ModelStreamEvent> StreamAsync(ModelRequest request, CancellationToken ct = default);
}

/// <summary>
/// Один запрос к модели.
///
/// <see cref="SystemPrompt"/> неизменен между итерациями и между сообщениями чата —
/// именно это включает prefix caching. Всё изменчивое живёт в <see cref="History"/>.
/// </summary>
public sealed class ModelRequest
{
    public required string SystemPrompt { get; init; }

    public required IReadOnlyList<ThreadItem> History { get; init; }

    public required IReadOnlyList<ToolSpec> Tools { get; init; }

    public string? Model { get; init; }

    public double? Temperature { get; init; }

    /// <summary>
    /// Уровень рассуждений reasoning-моделей: none | low | medium | high | xhigh | max.
    /// Null — не передавать параметр вовсе (провайдер применит свой дефолт).
    /// Прямой рычаг цена/качество: выше — дороже и медленнее, ниже — дешевле и быстрее,
    /// но может не хватить глубины на сложном многошаговом анализе.
    /// </summary>
    public string? ReasoningEffort { get; init; }
}

public abstract record ModelStreamEvent;

/// <summary>Кусок текстового ответа.</summary>
public sealed record TextDeltaEvent(string Text) : ModelStreamEvent;

/// <summary>
/// Модель собрала полный вызов тула. Аргументы приходят стримом по кускам,
/// но наружу отдаём только собранный вызов — частичный JSON бесполезен.
/// </summary>
public sealed record ToolCallEvent(string CallId, string Name, string ArgumentsJson) : ModelStreamEvent;

/// <summary>Поток закончился штатно.</summary>
public sealed record StreamCompletedEvent(TokenUsage? Usage) : ModelStreamEvent;

public sealed record TokenUsage(int PromptTokens, int CompletionTokens, int? CachedPromptTokens = null)
{
    public int TotalTokens => PromptTokens + CompletionTokens;
}

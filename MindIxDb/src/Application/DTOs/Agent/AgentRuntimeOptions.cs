/// <summary>
/// Настройки агента, секция "AgentRuntime".
///
/// Флаги plan-driven движка (UseAgent, EnableAutonomousAnalyst, MinConfidenceToFinish,
/// MaxRecoverableFailures, EnableStrictValidationGates, EnableAnalyticalMessageMetadata)
/// удалены вместе с ним: движок теперь один, порогов уверенности у него нет —
/// он останавливается, когда модель перестала запрашивать инструменты.
/// </summary>
public sealed class AgentRuntimeOptions
{
    /// <summary>Провайдер Chat Completions: "openai" или "deepseek".</summary>
    public string Provider { get; set; } = "openai";

    /// <summary>
    /// Идентификатор модели. Задаётся в appsettings; дефолт здесь — заведомо
    /// существующая модель, чтобы неверное значение в конфиге не роняло сервис молча.
    /// </summary>
    public string Model { get; set; } = "gpt-4.1";

    /// <summary>
    /// Уровень рассуждений для reasoning-моделей: none | low | medium | high | xhigh | max.
    /// Пусто/null — параметр не передаётся, действует дефолт провайдера.
    /// Работает только с моделями, которые reasoning_effort поддерживают
    /// (для DeepSeek не применяется, даже если задано).
    /// </summary>
    public string? ReasoningEffort { get; set; }

    /// <summary>Профиль лимитов из <see cref="Modes"/>.</summary>
    public string Mode { get; set; } = "standard";

    public Dictionary<string, AgentRuntimeModeOptions> Modes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Потолок итераций, если профиль не найден.</summary>
    public int MaxIterations { get; set; } = 12;

    /// <summary>Порог, после которого история сворачивается компакцией.</summary>
    public int CompactionTokenLimit { get; set; } = 60_000;

    /// <summary>Сколько токенов хвоста истории сохраняется дословно при компакции.</summary>
    public int KeepRecentTokens { get; set; } = 20_000;

    /// <summary>Сколько строк результата запроса видит модель. В UI уходят все.</summary>
    public int ModelVisibleRowLimit { get; set; } = 20;

    /// <summary>Долговременная память проекта (тулы recall / remember).</summary>
    public bool EnableAnalyticalMemory { get; set; }

    public AgentRuntimeModeOptions ResolveCurrentMode() =>
        !string.IsNullOrWhiteSpace(Mode) && Modes.TryGetValue(Mode, out var configured)
            ? configured
            : new AgentRuntimeModeOptions { MaxIterations = MaxIterations };
}

public sealed class AgentRuntimeModeOptions
{
    public int MaxIterations { get; set; } = 12;
}

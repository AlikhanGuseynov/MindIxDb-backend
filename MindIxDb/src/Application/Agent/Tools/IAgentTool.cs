namespace MindIxDb.Application.Agent.Tools;

/// <summary>Описание тула для модели. ParametersJsonSchema — JSON Schema объекта аргументов.</summary>
public sealed record ToolSpec(string Name, string Description, string ParametersJsonSchema);

/// <summary>
/// Результат вызова тула. Разделение на две части — центральное решение всей
/// архитектуры и то место, где чинится расход токенов.
///
/// <see cref="ModelVisibleContent"/> — то, что ложится в историю и едет в модель
/// в каждом последующем запросе. Обязано быть маленьким: превью, агрегаты, метаданные.
///
/// <see cref="Artifact"/> — то, что уходит в UI целиком: полная таблица, спека
/// графика. В историю не попадает никогда.
/// </summary>
public sealed record ToolOutcome(
    string ModelVisibleContent,
    bool Success,
    bool Truncated = false,
    object? Artifact = null,
    string? ArtifactKind = null,
    string? Title = null,
    string? Error = null)
{
    public static ToolOutcome Ok(string content, bool truncated = false) =>
        new(content, Success: true, Truncated: truncated);

    public static ToolOutcome Fail(string error) =>
        new($"Ошибка: {error}", Success: false, Error: error);
}

/// <summary>Один вызов тула в контексте текущего хода.</summary>
public sealed record ToolInvocation(string CallId, string ArgumentsJson, AgentTurnContext Context);

/// <summary>
/// Тул агента. Существующие ExecuteSqlHandler и BuildChartHandler переезжают сюда
/// почти без изменений — меняется только форма результата.
/// </summary>
public interface IAgentTool
{
    ToolSpec Spec { get; }

    Task<ToolOutcome> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default);
}

/// <summary>
/// Неизменяемый контекст хода: кто спрашивает, к какой базе, с какими лимитами.
/// Аналог TurnContext в Codex — снимок настроек на время одного хода.
/// </summary>
public sealed class AgentTurnContext
{
    public required long ChatId { get; init; }

    public required Guid MessageId { get; init; }

    public required long ProjectId { get; init; }

    public required long DatabaseId { get; init; }

    public required Guid UserId { get; init; }

    /// <summary>
    /// СУБД целевой базы: PostgreSql | MySql | Mssql.
    ///
    /// Уходит в системный промпт. Без этого модель пишет SQL «в среднем по больнице»
    /// и спотыкается на диалектных различиях — например, в Postgres нет
    /// round(double precision, int), хотя round(numeric, int) есть.
    /// </summary>
    public string DatabaseType { get; init; } = "PostgreSql";

    public int DefaultRowLimit { get; init; } = 200;

    /// <summary>Сколько строк результата видит модель. В UI уходят все.</summary>
    public int ModelVisibleRowLimit { get; init; } = 20;

    public int MaxIterations { get; init; } = 12;
}

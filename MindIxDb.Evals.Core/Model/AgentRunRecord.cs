using MindIxDb.Application.Agent;
using MindIxDb.Application.Agent.Protocol;

namespace MindIxDb.Evals.Core.Model;

/// <summary>
/// Результат одного прогона агента по сценарию.
///
/// Прежняя версия хранила весь AgentExecutionContext с Investigation, Results и
/// PlanHistory — состоянием plan-driven движка. В history-driven модели состояние
/// одно: линейная история. Она здесь и лежит целиком — по ней видно каждый шаг,
/// который сделал агент.
/// </summary>
public sealed class AgentRunRecord
{
    public required string ScenarioId { get; init; }

    public required string VariantId { get; init; }

    public required TurnResult Result { get; init; }

    /// <summary>Полная история хода: вопрос, вызовы тулов, их результаты, ответы.</summary>
    public required IReadOnlyList<ThreadItem> History { get; init; }

    public string? FinalAnswer => Result.Answer;

    public string? Error { get; init; }

    public TimeSpan Duration { get; init; }

    /// <summary>SQL, который агент реально выполнил, — самое полезное при разборе прогона.</summary>
    public IReadOnlyList<string> ExecutedSql => History
        .OfType<ToolCallItem>()
        .Where(call => call.ToolName == "execute_sql")
        .Select(call => call.ArgumentsJson)
        .ToList();

    public int ToolCallCount => History.OfType<ToolCallItem>().Count();
}

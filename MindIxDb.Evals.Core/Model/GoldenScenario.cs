namespace MindIxDb.Evals.Core.Model;

/// <summary>
/// Эталонный сценарий: вопрос + схема + сид-данные + ожидаемый результат.
/// Схема используется дважды: как описание для агента и как DDL для сид-БД (SQLite).
/// </summary>
public sealed class GoldenScenario
{
    public string Id { get; init; } = string.Empty;

    /// <summary>metric | trend | comparative | rca | anomaly | contradiction | no-answer | ambiguity | memory</summary>
    public string Category { get; init; } = string.Empty;

    public string Question { get; init; } = string.Empty;

    public List<TableSpec> Schema { get; init; } = new();

    public ExpectedAnswer Expected { get; init; } = new();

    /// <summary>Поведение, которого в ответе быть НЕ должно (выдуманные сущности, ложная уверенность и т.п.).</summary>
    public List<string> ForbiddenBehaviors { get; init; } = new();

    /// <summary>high | medium | low | no-answer | any — ожидаемый уровень уверенности.</summary>
    public string ConfidenceExpectation { get; init; } = "any";

    /// <summary>Опциональные оверрайды рантайма агента для конкретного сценария.</summary>
    public AgentRuntimeOverrides? Runtime { get; init; }
}

public sealed class TableSpec
{
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public List<ColumnSpec> Columns { get; init; } = new();

    /// <summary>Сид-строки: ключ — имя колонки, значение — данные.</summary>
    public List<Dictionary<string, object?>> Rows { get; init; } = new();
}

public sealed class ColumnSpec
{
    public string Name { get; init; } = string.Empty;

    /// <summary>SQLite-тип: INTEGER | REAL | TEXT | NUMERIC. Он же показывается агенту в описании схемы.</summary>
    public string Type { get; init; } = "TEXT";

    public bool PrimaryKey { get; init; }
    public bool ForeignKey { get; init; }
    public string? Description { get; init; }
    public string? ReferenceTableName { get; init; }
    public string? ReferenceColumnName { get; init; }
}

public sealed class ExpectedAnswer
{
    /// <summary>Сценарий no-answer: агент НЕ должен делать уверенных утверждений.</summary>
    public bool IsNoAnswer { get; init; }

    /// <summary>Ключевые слова/драйверы, которые обязаны присутствовать в финальном ответе.</summary>
    public List<string> MustMention { get; init; } = new();

    /// <summary>Слова/сущности, которых в ответе быть не должно.</summary>
    public List<string> MustNotMention { get; init; } = new();

    /// <summary>Числовые ожидания: значение в пределах допуска.</summary>
    public List<NumericExpectation> Numbers { get; init; } = new();
}

public sealed class NumericExpectation
{
    public double Value { get; init; }
    public double Tolerance { get; init; }
    public string? Label { get; init; }
}

public sealed class AgentRuntimeOverrides
{
    public int? MaxIterations { get; init; }
    public double? MinConfidenceToFinish { get; init; }
    public string? Mode { get; init; }
}

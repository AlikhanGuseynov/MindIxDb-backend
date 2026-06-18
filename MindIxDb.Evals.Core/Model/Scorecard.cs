namespace MindIxDb.Evals.Core.Model;

/// <summary>Оценка одной метрики. Applicable=false исключает метрику из взвешивания для этого сценария.</summary>
public sealed record MetricScore(string Name, double Score, double Weight, bool Applicable, string Detail)
{
    public static MetricScore NotApplicable(string name, string detail = "не применимо к категории")
        => new(name, 0, 0, false, detail);
}

public sealed class ScenarioResult
{
    public required string ScenarioId { get; init; }
    public required string Category { get; init; }
    public bool Pass { get; init; }

    /// <summary>Взвешенная оценка 0..1 по применимым метрикам.</summary>
    public double WeightedScore { get; init; }

    public List<MetricScore> Metrics { get; init; } = new();

    /// <summary>Сработавшие critical-failure правила — жёсткий стоп независимо от баллов.</summary>
    public List<string> CriticalFailures { get; init; } = new();

    public string? FailReason { get; init; }
    public string? FinalAnswer { get; init; }
    public TimeSpan Duration { get; init; }
}

public sealed class Scorecard
{
    public required IReadOnlyList<ScenarioResult> Results { get; init; }
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public string? Label { get; init; }

    public int Total => Results.Count;
    public int Passed => Results.Count(r => r.Pass);
    public int Failed => Total - Passed;
    public int CriticalFailureCount => Results.Count(r => r.CriticalFailures.Count > 0);

    /// <summary>Среднее по WeightedScore всех сценариев (0..1).</summary>
    public double WeightedAverage => Results.Count == 0 ? 0 : Results.Average(r => r.WeightedScore);

    /// <summary>Множество id сценариев, которые прошли — для анти-дрейф сравнения.</summary>
    public ISet<string> PassingIds => Results.Where(r => r.Pass).Select(r => r.ScenarioId).ToHashSet();
}

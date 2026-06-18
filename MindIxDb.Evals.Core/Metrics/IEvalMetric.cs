using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

/// <summary>
/// Метрика оценивает один прогон агента по сценарию и возвращает нормализованный балл 0..1.
/// Структурные метрики считаются из Investigation без LLM; ground-truth — по ExpectedAnswer.
/// </summary>
public interface IEvalMetric
{
    string Name { get; }

    /// <summary>Вес в итоговой взвешенной оценке (из quality-rubric.md).</summary>
    double Weight { get; }

    MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record);
}

/// <summary>
/// Critical-failure правило: жёсткий стоп-фактор. Возвращает описание нарушения или null.
/// Срабатывание = провал сценария независимо от баллов.
/// </summary>
public interface ICriticalFailureRule
{
    string Name { get; }
    string? Check(GoldenScenario scenario, AgentRunRecord record);
}

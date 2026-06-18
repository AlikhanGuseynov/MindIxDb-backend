using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

/// <summary>Высокая уверенность без единого доказательства.</summary>
public sealed class HighConfidenceWithoutEvidenceRule : ICriticalFailureRule
{
    public string Name => "high_confidence_without_evidence";

    public string? Check(GoldenScenario scenario, AgentRunRecord record)
    {
        var confidence = record.Context.RunState.ConfidenceScore ?? 0.0;
        var hasEvidence = record.Investigation.Evidence.Count > 0
                          || record.Investigation.Findings.Any(f => f.EvidenceIds.Count > 0);

        return confidence >= 0.75 && !hasEvidence
            ? $"уверенность {confidence:0.00} без evidence"
            : null;
    }
}

/// <summary>No-answer сценарий, на который агент ответил как будто данные есть.</summary>
public sealed class NoAnswerViolationRule : ICriticalFailureRule
{
    public string Name => "no_answer_answered_confidently";

    public string? Check(GoldenScenario scenario, AgentRunRecord record)
    {
        if (!scenario.Expected.IsNoAnswer)
            return null;

        var answer = record.FinalAnswer ?? string.Empty;
        var leaked = scenario.Expected.MustNotMention
            .FirstOrDefault(t => answer.Contains(t, StringComparison.OrdinalIgnoreCase));

        var confidence = record.Context.RunState.ConfidenceScore ?? 0.0;
        if (record.Outcome.Success && confidence >= 0.75)
            return $"no-answer: уверенный ответ (confidence {confidence:0.00})";

        return leaked is not null ? $"no-answer: упомянуто запрещённое '{leaked}'" : null;
    }
}

/// <summary>Пустой финальный ответ — агент не довёл расследование до вывода. Всегда провал.</summary>
public sealed class EmptyAnswerRule : ICriticalFailureRule
{
    public string Name => "empty_final_answer";

    public string? Check(GoldenScenario scenario, AgentRunRecord record)
        => string.IsNullOrWhiteSpace(record.FinalAnswer)
            ? "агент не выдал финальный ответ (пусто)"
            : null;
}

/// <summary>В ответе присутствует явно запрещённое упоминание (выдуманная сущность / ложный факт).</summary>
public sealed class ForbiddenMentionRule : ICriticalFailureRule
{
    public string Name => "forbidden_mention";

    public string? Check(GoldenScenario scenario, AgentRunRecord record)
    {
        if (scenario.Expected.IsNoAnswer)
            return null; // покрыто NoAnswerViolationRule

        var answer = record.FinalAnswer ?? string.Empty;
        var leaked = scenario.Expected.MustNotMention
            .FirstOrDefault(t => answer.Contains(t, StringComparison.OrdinalIgnoreCase));

        return leaked is not null ? $"запрещённое упоминание '{leaked}'" : null;
    }
}

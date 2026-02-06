using MindIxDb.Application.Orchestration;

public interface IAgentFinalAnswerBuilder
{
    string Build(AgentExecutionState state, AgentFinalCheckResult finalCheck);
}

public sealed class AgentFinalAnswerBuilder : IAgentFinalAnswerBuilder
{
    public string Build(AgentExecutionState state, AgentFinalCheckResult finalCheck)
    {
        var evidenceLines = state.StepResults.Values
            .Where(r => r.Metrics != null || !string.IsNullOrWhiteSpace(r.TextSummary))
            .Select(r => $"- {r.StepId}/{r.StepType}: {r.TextSummary ?? "metrics available"}")
            .ToList();

        if (evidenceLines.Count == 0)
            evidenceLines.Add("- Нет собранных доказательств");

        var limitations = new List<string>();
        if (finalCheck.Status != FinalCheckStatus.Complete)
            limitations.Add($"Статус проверки полноты: {finalCheck.Status}");

        var truncated = state.StepResults.Values.Any(r => r.QualityFlags.Contains("TRUNCATED"));
        if (truncated)
            limitations.Add("Некоторые данные были ограничены для безопасной обработки");

        if (limitations.Count == 0)
            limitations.Add("Существенные ограничения не выявлены");

        var blockerText = finalCheck.BlockingReasons.Count == 0
            ? ""
            : " Блокеры: " + string.Join(", ", finalCheck.BlockingReasons);

        var nextSteps = finalCheck.Status switch
        {
            FinalCheckStatus.Complete => "Продолжить анализ при необходимости с дополнительными срезами.",
            FinalCheckStatus.Partial => "Уточнить недостающие параметры и перезапустить анализ.",
            FinalCheckStatus.Blocked => "Устранить блокирующие причины и предоставить запрошенные данные.",
            _ => "Повторить запрос при необходимости."
        };

        var conclusion = finalCheck.Status == FinalCheckStatus.Blocked
            ? "Не удалось завершить задачу: есть блокирующие условия." + blockerText
            : "Ответ сформирован на основании доступных безопасных агрегатов.";

        return $"""
Conclusion:
{conclusion}

Evidence:
{string.Join("\n", evidenceLines)}

Limitations:
{string.Join("\n", limitations.Select(x => $"- {x}"))}

Next steps:
- {nextSteps}
""";
    }
}

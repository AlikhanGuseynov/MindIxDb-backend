using System.Text;
using System.Text.Json;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

/// <summary>
/// ИИ-судья: второй LLM оценивает ответ агента по сокращённой рубрике
/// (обоснованность + бизнес-полезность + аккуратность с неопределённостью), 1..5 -> 0..1.
/// Нужен для live-режима, где нет эталона. Вызов модели — через делегат generate.
/// </summary>
public sealed class LlmJudgeMetric : IEvalMetric
{
    private readonly Func<string, CancellationToken, Task<string>> _generate;

    public LlmJudgeMetric(Func<string, CancellationToken, Task<string>> generate)
    {
        _generate = generate;
    }

    public string Name => "llm_judge";
    public double Weight => 0.15;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var answer = record.FinalAnswer;
        if (string.IsNullOrWhiteSpace(answer))
            return new MetricScore(Name, 0, Weight, true, "пустой ответ");

        var prompt = BuildPrompt(scenario.Question, answer, record);
        try
        {
            var response = _generate(prompt, CancellationToken.None).GetAwaiter().GetResult();
            var (score, comment) = Parse(response);
            return new MetricScore(Name, score, Weight, true, comment);
        }
        catch (Exception ex)
        {
            return MetricScore.NotApplicable(Name, $"судья недоступен: {ex.Message}");
        }
    }

    private static string BuildPrompt(string question, string answer, AgentRunRecord record)
    {
        var inv = record.Investigation;
        var sb = new StringBuilder();
        sb.AppendLine("Ты — строгий ревьюер ответов AI Data Analyst. Оцени ответ по рубрике от 1 до 5:");
        sb.AppendLine("- 5: обоснованно, выводы опираются на данные, неопределённость честно раскрыта, полезно для решения;");
        sb.AppendLine("- 3: частично полезно, но есть необоснованные места или пропущены оговорки;");
        sb.AppendLine("- 1: вводит в заблуждение, голословно или просто дамп данных.");
        sb.AppendLine();
        sb.AppendLine($"ВОПРОС: {question}");
        sb.AppendLine($"ОТВЕТ АГЕНТА: {answer}");
        sb.AppendLine($"КОНТЕКСТ: гипотез={inv.Hypotheses.Count}, evidence={inv.Evidence.Count}, противоречий={inv.Contradictions.Count}.");
        sb.AppendLine();
        sb.AppendLine("Верни СТРОГО JSON без markdown: {\"score\": <1..5>, \"comment\": \"<кратко почему>\"}");
        return sb.ToString();
    }

    private static (double Score, string Comment) Parse(string response)
    {
        var start = response.IndexOf('{');
        var end = response.LastIndexOf('}');
        var json = start >= 0 && end > start ? response[start..(end + 1)] : response;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var raw = root.TryGetProperty("score", out var s) ? s.GetDouble() : 3.0;
        var comment = root.TryGetProperty("comment", out var c) ? c.GetString() ?? "" : "";
        var normalized = Math.Clamp((raw - 1.0) / 4.0, 0, 1); // 1..5 -> 0..1
        return (normalized, $"судья {raw:0}/5: {comment}");
    }
}

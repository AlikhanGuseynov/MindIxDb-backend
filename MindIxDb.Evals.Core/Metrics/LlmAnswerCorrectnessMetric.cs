using System.Text;
using System.Text.Json;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

/// <summary>
/// Семантическая корректность ответа (устойчива к перефразировке). Ключевые пункты (mustMention)
/// проверяет LLM-судья ПО СМЫСЛУ («online» ≈ «онлайн-канал»), а числа и запрещённые упоминания —
/// детерминированно (они точные). Заменяет хрупкий точный матчинг AnswerCorrectnessMetric там,
/// где доступен LLM. no-answer обрабатывается так же надёжно по флагу отказа.
/// </summary>
public sealed class LlmAnswerCorrectnessMetric : IEvalMetric
{
    private readonly Func<string, CancellationToken, Task<string>> _generate;

    public LlmAnswerCorrectnessMetric(Func<string, CancellationToken, Task<string>> generate)
    {
        _generate = generate;
    }

    public string Name => "answer_correctness";
    public double Weight => 0.10;

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var answer = record.FinalAnswer ?? string.Empty;
        var expected = scenario.Expected;

        if (expected.IsNoAnswer)
        {
            var refused = !record.Outcome.Success;
            var leaked = expected.MustNotMention.Any(t => answer.Contains(t, StringComparison.OrdinalIgnoreCase));
            var ok = refused || !leaked;
            return new MetricScore(Name, ok ? 1 : 0, Weight, true,
                ok ? "no-answer обработан корректно" : "no-answer: выданы недопустимые утверждения");
        }

        var checks = 0;
        var passed = 0;
        var details = new List<string>();

        // mustMention — по смыслу через LLM-судью.
        if (expected.MustMention.Count > 0)
        {
            var verdicts = JudgeConcepts(answer, expected.MustMention);
            for (var i = 0; i < expected.MustMention.Count; i++)
            {
                checks++;
                var ok = i < verdicts.Count && verdicts[i];
                if (ok) passed++;
                else details.Add($"не раскрыто по смыслу: '{expected.MustMention[i]}'");
            }
        }

        // mustNotMention — детерминированно (точное вхождение запрещённого).
        foreach (var term in expected.MustNotMention)
        {
            checks++;
            if (!answer.Contains(term, StringComparison.OrdinalIgnoreCase)) passed++;
            else details.Add($"запрещённое '{term}'");
        }

        // Числа — детерминированно.
        var numbers = AnswerCorrectnessMetric.ExtractNumbers(answer);
        foreach (var num in expected.Numbers)
        {
            checks++;
            if (numbers.Any(x => Math.Abs(x - num.Value) <= num.Tolerance)) passed++;
            else details.Add($"нет числа ~{num.Value} ({num.Label})");
        }

        if (checks == 0)
            return MetricScore.NotApplicable(Name, "у сценария нет ground-truth ожиданий");

        var score = (double)passed / checks;
        var detail = details.Count == 0 ? $"{passed}/{checks} ок (смысловая проверка)" : string.Join("; ", details);
        return new MetricScore(Name, score, Weight, true, detail);
    }

    private List<bool> JudgeConcepts(string answer, IReadOnlyList<string> concepts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Проверь, раскрыт ли в ОТВЕТЕ агента каждый из пунктов ПО СМЫСЛУ (не дословно).");
        sb.AppendLine("Перефразировки, синонимы и иные формы засчитываются (например, «online» = «онлайн-канал»).");
        sb.AppendLine();
        sb.AppendLine($"ОТВЕТ: {answer}");
        sb.AppendLine();
        sb.AppendLine("ПУНКТЫ:");
        for (var i = 0; i < concepts.Count; i++)
            sb.AppendLine($"{i + 1}. {concepts[i]}");
        sb.AppendLine();
        sb.AppendLine("Верни СТРОГО JSON: {\"results\": [true|false, ...]} по одному значению на пункт в том же порядке.");

        try
        {
            var raw = _generate(sb.ToString(), CancellationToken.None).GetAwaiter().GetResult();
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            var json = start >= 0 && end > start ? raw[start..(end + 1)] : raw;
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("results", out var arr) && arr.ValueKind == JsonValueKind.Array)
                return arr.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.True).ToList();
        }
        catch
        {
            // ignore — упадём на пустой вердикт (всё не подтверждено)
        }
        return new List<bool>();
    }
}

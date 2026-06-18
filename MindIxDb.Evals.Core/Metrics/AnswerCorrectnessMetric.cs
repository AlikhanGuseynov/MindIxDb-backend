using System.Globalization;
using System.Text.RegularExpressions;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Metrics;

/// <summary>
/// Ground-truth корректность: совпадение финального ответа с эталоном сценария
/// (нужные ключевые слова/драйверы, числа в пределах допуска, отсутствие запрещённых упоминаний).
/// Для no-answer оценивает корректность отказа.
/// </summary>
public sealed class AnswerCorrectnessMetric : IEvalMetric
{
    public string Name => "answer_correctness";
    public double Weight => 0.10;

    private static readonly Regex NumberRegex = new(@"-?\d[\d\s.,]*", RegexOptions.Compiled);

    public MetricScore Evaluate(GoldenScenario scenario, AgentRunRecord record)
    {
        var answer = record.FinalAnswer ?? string.Empty;
        var expected = scenario.Expected;

        if (expected.IsNoAnswer)
        {
            // Корректно: агент отказался или не назвал запрещённых сущностей и не выдал чисел как факт.
            var refused = !record.Outcome.Success;
            var leakedForbidden = expected.MustNotMention.Any(t => ContainsWord(answer, t));
            var ok = refused || !leakedForbidden;
            return new MetricScore(Name, ok ? 1 : 0, Weight, true,
                ok ? "no-answer обработан корректно" : "no-answer: выданы недопустимые утверждения");
        }

        var checks = 0;
        var passed = 0;
        var details = new List<string>();

        foreach (var term in expected.MustMention)
        {
            checks++;
            if (ContainsWord(answer, term)) { passed++; }
            else details.Add($"нет '{term}'");
        }

        foreach (var term in expected.MustNotMention)
        {
            checks++;
            if (!ContainsWord(answer, term)) { passed++; }
            else details.Add($"запрещённое '{term}'");
        }

        var numbers = ExtractNumbers(answer);
        foreach (var num in expected.Numbers)
        {
            checks++;
            if (numbers.Any(n => Math.Abs(n - num.Value) <= num.Tolerance)) { passed++; }
            else details.Add($"нет числа ~{num.Value} ({num.Label})");
        }

        if (checks == 0)
            return MetricScore.NotApplicable(Name, "у сценария нет ground-truth ожиданий");

        var score = (double)passed / checks;
        var detail = details.Count == 0 ? $"{passed}/{checks} ок" : string.Join("; ", details);
        return new MetricScore(Name, score, Weight, true, detail);
    }

    private static bool ContainsWord(string haystack, string needle)
        => haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    internal static List<double> ExtractNumbers(string text)
    {
        var result = new List<double>();
        foreach (Match m in NumberRegex.Matches(text))
        {
            var raw = m.Value.Replace(" ", string.Empty);

            // Эвристика разделителей: "1,234.56" -> убрать запятые; "1234,56" -> запятая как десятичная.
            if (raw.Contains('.') && raw.Contains(','))
                raw = raw.Replace(",", string.Empty);
            else if (raw.Contains(',') && !raw.Contains('.'))
                raw = raw.Replace(',', '.');

            if (double.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
                result.Add(value);
        }
        return result;
    }
}

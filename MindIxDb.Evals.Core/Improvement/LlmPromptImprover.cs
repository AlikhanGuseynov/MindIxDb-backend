using System.Text;
using System.Text.Json;
using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Improvement;

/// <summary>
/// Улучшатель на базе LLM: формирует мета-промпт из провалов и просит переписать intro агента.
/// Вызов модели инкапсулирован делегатом generate (обычно EvalHarness.GenerateWithModelAsync),
/// чтобы переиспользовать боевые ключи/абстракцию провайдера.
/// </summary>
public sealed class LlmPromptImprover : IPromptImprover
{
    private readonly Func<string, CancellationToken, Task<string>> _generate;

    public LlmPromptImprover(Func<string, CancellationToken, Task<string>> generate)
    {
        _generate = generate;
    }

    public async Task<ImprovementProposal> ProposeAsync(
        PromptVariant current,
        string currentIntro,
        IReadOnlyList<ScenarioResult> failures,
        int iteration,
        CancellationToken ct = default)
    {
        var metaPrompt = BuildMetaPrompt(currentIntro, failures);
        var response = await _generate(metaPrompt, ct);

        var (intro, rationale) = ParseResponse(response, fallbackIntro: currentIntro);

        return new ImprovementProposal
        {
            VariantId = $"iter{iteration}",
            NewIntro = intro,
            Rationale = rationale
        };
    }

    private static string BuildMetaPrompt(string currentIntro, IReadOnlyList<ScenarioResult> failures)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Ты — инженер по промптам для автономного AI Data Analyst.");
        sb.AppendLine("Тебе дан текущий системный intro агента и список сценариев, которые он провалил на eval-прогоне.");
        sb.AppendLine("Перепиши ТОЛЬКО intro так, чтобы устранить причины провалов, не сломав остальное поведение.");
        sb.AppendLine("Не меняй формат ответа агента, не упоминай конкретные тестовые данные, не хардкодь ответы.");
        sb.AppendLine();
        sb.AppendLine("=== ТЕКУЩИЙ INTRO ===");
        sb.AppendLine(currentIntro);
        sb.AppendLine();
        sb.AppendLine("=== СЛАБЫЕ СЦЕНАРИИ (нужно поднять качество) ===");
        foreach (var f in failures)
        {
            sb.AppendLine($"- [{f.ScenarioId}] категория={f.Category}, оценка={f.WeightedScore:0.00}, {(f.Pass ? "PASS" : "FAIL")}");
            if (!string.IsNullOrWhiteSpace(f.FailReason))
                sb.AppendLine($"  причина провала: {f.FailReason}");
            if (f.CriticalFailures.Count > 0)
                sb.AppendLine($"  critical: {string.Join("; ", f.CriticalFailures)}");

            var weakMetrics = f.Metrics
                .Where(m => m.Applicable && m.Score < 0.7)
                .OrderBy(m => m.Score)
                .Select(m => $"{m.Name}={m.Score:0.00} ({m.Detail})");
            var weakList = string.Join("; ", weakMetrics);
            if (!string.IsNullOrWhiteSpace(weakList))
                sb.AppendLine($"  слабые метрики: {weakList}");

            if (!string.IsNullOrWhiteSpace(f.FinalAnswer))
                sb.AppendLine($"  ответ агента: {Truncate(f.FinalAnswer, 400)}");
        }
        sb.AppendLine();
        sb.AppendLine("Верни СТРОГО JSON без markdown: {\"intro\": \"<новый intro>\", \"rationale\": \"<что и почему изменил>\"}");
        return sb.ToString();
    }

    private static (string Intro, string Rationale) ParseResponse(string response, string fallbackIntro)
    {
        var json = ExtractJson(response);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var intro = root.TryGetProperty("intro", out var i) ? i.GetString() : null;
            var rationale = root.TryGetProperty("rationale", out var r) ? r.GetString() : null;
            return (string.IsNullOrWhiteSpace(intro) ? fallbackIntro : intro!, rationale ?? string.Empty);
        }
        catch
        {
            return (fallbackIntro, "не удалось разобрать ответ улучшателя — intro не изменён");
        }
    }

    private static string ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : text;
    }

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..max] + "…";
}

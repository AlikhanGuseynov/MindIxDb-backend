using Microsoft.Extensions.Configuration;
using MindIxDb.Evals.Core;
using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Improvement;
using MindIxDb.Evals.Core.Metrics;
using MindIxDb.Evals.Core.Model;
using MindIxDb.Evals.Core.Reporting;

var command = args.Length > 0 ? args[0].ToLowerInvariant() : "measure";

var config = EvalConfig.Load();
if (!EvalConfig.HasAnyAiKey(config))
{
    Console.Error.WriteLine("Не задан ни один ключ LLM (OpenAI:ApiKey / Gemini:ApiKey / DeepSeek:ApiKey).");
    Console.Error.WriteLine("Задай переменные окружения (напр. OpenAI__ApiKey=...) или appsettings.evals.json.");
    return 1;
}

if (command == "live")
{
    var question = args.Length > 1 ? string.Join(' ', args.Skip(1)) : null;
    return await LiveAsync(config, question);
}

var scenariosDir = ScenarioLoader.DefaultDirectory;
var scenarios = ScenarioLoader.LoadDirectory(scenariosDir);
Console.WriteLine($"Сценариев загружено: {scenarios.Count} из {scenariosDir}");

using var harness = new EvalHarness(config);
var evaluator = new EvalEvaluator();

switch (command)
{
    case "measure":
        await MeasureAsync(harness, evaluator, scenarios);
        return 0;

    case "improve":
        var iterations = args.Length > 1 && int.TryParse(args[1], out var n) ? n : 3;
        await ImproveAsync(harness, evaluator, scenarios, config, iterations);
        return 0;

    default:
        Console.Error.WriteLine($"Неизвестная команда '{command}'. Доступно: measure | improve [N].");
        return 1;
}

static async Task MeasureAsync(EvalHarness harness, EvalEvaluator evaluator, IReadOnlyList<GoldenScenario> scenarios)
{
    var pairs = new List<(GoldenScenario, AgentRunRecord)>();
    foreach (var scenario in scenarios)
    {
        Console.WriteLine($"Прогон: {scenario.Id}…");
        var record = await harness.RunAsync(scenario, PromptVariant.Baseline);
        pairs.Add((scenario, record));
    }

    var scorecard = evaluator.Run(pairs, "baseline");
    Console.WriteLine();
    Console.WriteLine(ScorecardFormatter.Format(scorecard));
}

static async Task ImproveAsync(
    EvalHarness harness,
    EvalEvaluator evaluator,
    IReadOnlyList<GoldenScenario> scenarios,
    IConfiguration config,
    int iterations)
{
    var model = PickImproverModel(config);
    Console.WriteLine($"Улучшатель использует модель: {model}");

    var improver = new LlmPromptImprover((prompt, ct) => harness.GenerateWithModelAsync(model, prompt, ct));
    var loop = new ImprovementLoop(harness, evaluator, improver, scenarios);

    var result = await loop.RunAsync(
        maxIterations: iterations,
        log: Console.WriteLine,
        onIteration: rec =>
        {
            Console.WriteLine($"  [{rec.VariantId}] {(rec.Accepted ? "ПРИНЯТО" : "откат")}: {rec.Rationale}");
        });

    Console.WriteLine();
    Console.WriteLine(ScorecardFormatter.Format(result.Baseline, verbose: false));
    Console.WriteLine(ScorecardFormatter.Format(result.Best, verbose: false));
    Console.WriteLine($"Итог: avg {result.Baseline.WeightedAverage:0.000} -> {result.Best.WeightedAverage:0.000}");

    if (result.BestVariant.IntroOverride is not null)
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"best-intro-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt");
        await File.WriteAllTextAsync(path, result.BestIntro);
        Console.WriteLine($"Лучший intro сохранён: {path}");
    }
    else
    {
        Console.WriteLine("Улучшений не принято — baseline остаётся лучшим.");
    }
}

static async Task<int> LiveAsync(IConfiguration config, string? question)
{
    using var harness = new LiveEvalHarness(config);

    Console.WriteLine("Поиск реальных баз приложения…");
    var targets = await harness.DiscoverAsync();
    if (targets.Count == 0)
    {
        Console.Error.WriteLine("В базе приложения нет ни одной подключённой базы данных.");
        return 1;
    }

    Console.WriteLine($"Найдено баз: {targets.Count}");
    foreach (var t in targets)
        Console.WriteLine($"  db#{t.DatabaseId} \"{t.DatabaseName}\" ({t.DatabaseType}) — таблиц: {t.TableCount}, проект: {t.ProjectName}, владелец: {t.OwnerEmail}");

    if (question is null)
    {
        Console.WriteLine();
        Console.WriteLine("Чтобы прогнать вопрос на лучшей базе:");
        Console.WriteLine("  dotnet run --project MindIxDb.Evals live \"ваш вопрос\"");
        return 0;
    }

    var target = targets[0]; // больше всего таблиц
    if (target.TableCount == 0)
    {
        Console.Error.WriteLine("У выбранной базы нет метаданных схемы (таблиц) — агенту не на что опереться.");
        return 1;
    }

    Console.WriteLine();
    Console.WriteLine($"Прогон на db#{target.DatabaseId} \"{target.DatabaseName}\": {question}");
    var record = await harness.RunAsync(question, target);

    var metrics = DefaultMetrics.Metrics
        .Append(new LlmJudgeMetric((p, ct) => harness.GenerateWithModelAsync(AiModel.Gpt41, p, ct)))
        .ToList();
    var evaluator = new EvalEvaluator(metrics);

    var scenario = new GoldenScenario { Id = record.ScenarioId, Category = "live", Question = question };
    var result = evaluator.Evaluate(scenario, record);

    Console.WriteLine();
    Console.WriteLine("=== ОТВЕТ АГЕНТА ===");
    Console.WriteLine(record.FinalAnswer ?? "(пусто)");
    Console.WriteLine();
    Console.WriteLine($"=== ОЦЕНКА === score={result.WeightedScore:0.000}, {(result.Pass ? "PASS" : "FAIL")}, {record.Duration.TotalSeconds:0.0}s");
    foreach (var m in result.Metrics.Where(m => m.Applicable))
        Console.WriteLine($"  - {m.Name}: {m.Score:0.00}  ({m.Detail})");
    if (result.CriticalFailures.Count > 0)
        Console.WriteLine($"  critical: {string.Join("; ", result.CriticalFailures)}");
    if (record.Error is not null)
        Console.WriteLine($"  ошибка: {record.Outcome.ErrorMessage}");

    return 0;
}

static AiModel PickImproverModel(IConfiguration config)
{
    if (!string.IsNullOrWhiteSpace(config["OpenAI:ApiKey"]))
        return AiModel.Gpt41;
    if (!string.IsNullOrWhiteSpace(config["DeepSeek:ApiKey"]))
        return AiModel.DeepSeekChat;
    return AiModel.GeminiPro;
}

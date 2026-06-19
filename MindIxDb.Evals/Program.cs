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

if (command == "live-improve")
{
    var iters = args.Length > 1 && int.TryParse(args[1], out var n) ? n : 2;
    return await LiveImproveAsync(config, iters);
}

if (command == "live-convo")
{
    return await LiveConvoAsync(config);
}

if (command == "live-charts")
{
    return await LiveChartsAsync(config);
}

if (command == "live-clarify")
{
    return await LiveClarifyAsync(config);
}

if (command == "live-improve-convo")
{
    var iters = args.Length > 1 && int.TryParse(args[1], out var n) ? n : 1;
    return await LiveImproveConvoAsync(config, iters);
}

if (command == "live-logic-suite")
{
    return await LogicSuiteRunner.RunQuestionsAsync(config);
}

if (command == "live-conversation-suite")
{
    return await LogicSuiteRunner.RunConversationsAsync(config);
}

var scenariosDir = ScenarioLoader.DefaultDirectory;
var scenarios = ScenarioLoader.LoadDirectory(scenariosDir);
Console.WriteLine($"Сценариев загружено: {scenarios.Count} из {scenariosDir}");

using var harness = new EvalHarness(config);
// Семантическая корректность (устойчива к перефразировке): mustMention судит LLM по смыслу.
var evaluator = new EvalEvaluator(
    DefaultMetrics.WithSemanticCorrectness((p, ct) => harness.GenerateWithModelAsync(AiModel.Gpt41Mini, p, ct)));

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
        Console.Error.WriteLine($"Неизвестная команда '{command}'. Доступно: measure | improve [N] | live [вопрос] | live-improve [N] | live-convo | live-improve-convo [N] | live-charts | live-clarify | live-logic-suite | live-conversation-suite.");
        return 1;
}

static async Task MeasureAsync(EvalHarness harness, EvalEvaluator evaluator, IReadOnlyList<GoldenScenario> scenarios)
{
    var repeats = Repeats();
    if (repeats > 1) Console.WriteLine($"Усреднение по {repeats} прогонам (EVAL_REPEATS).");

    var cards = new List<Scorecard>();
    for (var pass = 0; pass < repeats; pass++)
    {
        var pairs = new List<(GoldenScenario, AgentRunRecord)>();
        foreach (var scenario in scenarios)
        {
            Console.WriteLine($"Прогон{(repeats > 1 ? $" {pass + 1}/{repeats}" : "")}: {scenario.Id}…");
            pairs.Add((scenario, await harness.RunAsync(scenario, PromptVariant.Baseline)));
        }
        cards.Add(evaluator.Run(pairs, $"pass{pass + 1}"));
    }

    var scorecard = EvalAggregation.AverageScorecards(cards, "baseline");
    Console.WriteLine();
    Console.WriteLine(ScorecardFormatter.Format(scorecard));
}

static int Repeats()
    => int.TryParse(Environment.GetEnvironmentVariable("EVAL_REPEATS"), out var r) && r > 0 ? r : 1;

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
    var repeats = Repeats();
    if (repeats > 1) Console.WriteLine($"Усреднение по {repeats} прогонам (EVAL_REPEATS).");
    var loop = new ImprovementLoop(
        improver,
        harness.GetBaselineIntro,
        async (variant, ct) =>
        {
            var cards = new List<Scorecard>();
            for (var pass = 0; pass < repeats; pass++)
            {
                var pairs = new List<(GoldenScenario, AgentRunRecord)>();
                foreach (var scenario in scenarios)
                    pairs.Add((scenario, await harness.RunAsync(scenario, variant, ct)));
                cards.Add(evaluator.Run(pairs, variant.Id));
            }
            return EvalAggregation.AverageScorecards(cards, variant.Id);
        });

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

    var metrics = DefaultMetrics
        .WithSemanticCorrectness((p, ct) => harness.GenerateWithModelAsync(AiModel.Gpt41Mini, p, ct))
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

static async Task<int> LiveImproveConvoAsync(IConfiguration config, int iterations)
{
    using var harness = new LiveEvalHarness(config);

    var targets = await harness.DiscoverAsync();
    var target = targets.FirstOrDefault(t => t.TableCount > 0);
    if (target is null)
    {
        Console.Error.WriteLine("Нет базы со схемой — multi-turn цикл запускать не на чем.");
        return 1;
    }
    Console.WriteLine($"База: db#{target.DatabaseId} \"{target.DatabaseName}\", таблиц: {target.TableCount}");

    // Multi-turn сценарии: 2-й/3-й ход осмыслены только в контексте предыдущих (проверка памяти сессии).
    var convos = new (string Id, string[] Turns)[]
    {
        ("revenue-followup", new[]
        {
            "Покажи суммарную выручку по месяцам за 1997 год.",
            "А в каком из этих месяцев выручка была максимальной и в каком минимальной?",
            "С чем может быть связан этот минимум?"
        }),
        ("products-followup", new[]
        {
            "Какие 5 продуктов принесли наибольшую выручку за всё время?",
            "А кто поставщик самого прибыльного из них?"
        })
    };

    var model = PickImproverModel(config);
    Console.WriteLine($"Улучшатель/судья: {model}. Диалогов: {convos.Length}, итераций: {iterations}");

    var improver = new LlmPromptImprover((prompt, ct) => harness.GenerateWithModelAsync(model, prompt, ct));

    var loop = new ImprovementLoop(
        improver,
        harness.GetBaselineIntro,
        async (variant, ct) =>
        {
            var results = new List<ScenarioResult>();
            foreach (var convo in convos)
            {
                var turns = await harness.RunConversationAsync(convo.Turns, target, variant, ct);
                var (score, comment) = await JudgeMemoryAsync(harness, model, convo.Turns, turns);
                var hasEmpty = turns.Any(t => string.IsNullOrWhiteSpace(t.Answer));
                var pass = !hasEmpty && score >= 0.6;
                results.Add(new ScenarioResult
                {
                    ScenarioId = convo.Id,
                    Category = "memory",
                    Pass = pass,
                    WeightedScore = score,
                    Metrics = new List<MetricScore> { new("memory_context", score, 1.0, true, comment) },
                    CriticalFailures = hasEmpty ? new List<string> { "empty_final_answer: пустой ответ в диалоге" } : new(),
                    FailReason = pass ? null : (hasEmpty ? "пустой ответ в одном из ходов" : $"память/контекст слабо ({score:0.00})"),
                    FinalAnswer = turns.LastOrDefault()?.Answer
                });
            }
            return new Scorecard { Results = results, Label = variant.Id };
        });

    var result = await loop.RunAsync(
        maxIterations: iterations,
        log: Console.WriteLine,
        onIteration: rec => Console.WriteLine($"  [{rec.VariantId}] {(rec.Accepted ? "ПРИНЯТО" : "откат")}: {rec.Rationale}"));

    Console.WriteLine();
    Console.WriteLine(ScorecardFormatter.Format(result.Baseline));
    Console.WriteLine(ScorecardFormatter.Format(result.Best));
    Console.WriteLine($"Итог (память): avg {result.Baseline.WeightedAverage:0.000} -> {result.Best.WeightedAverage:0.000}");

    if (result.BestVariant.IntroOverride is not null)
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"best-intro-convo-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt");
        await File.WriteAllTextAsync(path, result.BestIntro);
        Console.WriteLine($"Лучший intro сохранён: {path}");
    }
    else
    {
        Console.WriteLine("Улучшений не принято — baseline остаётся лучшим.");
    }
    return 0;
}

static async Task<(double Score, string Comment)> JudgeMemoryAsync(
    LiveEvalHarness harness, AiModel model, string[] turns, IReadOnlyList<ConversationTurn> answers)
{
    var dialog = string.Join("\n", turns.Select((q, i) =>
        $"Ход {i + 1} — вопрос: {q}\nХод {i + 1} — ответ: {(i < answers.Count ? answers[i].Answer : "(нет)")}"));

    var prompt = $$"""
        Оцени внутрисессионную память агента: использовал ли он контекст ПРЕДЫДУЩИХ ходов в поздних ответах.
        Поздние вопросы («в этих месяцах», «этого продукта», «этот минимум») осмыслены только с учётом ранних ходов.
        Память сильная (5), если поздние ответы корректно опираются на ранее полученные данные, не теряют тему и не переспрашивают очевидное.
        Память слабая (1), если агент теряет контекст, отвечает невпопад или игнорирует ссылки на прошлые ходы.

        {{dialog}}

        Верни СТРОГО JSON: {"score": <1..5>, "comment": "<кратко что с памятью>"}
        """;

    try
    {
        var raw = await harness.GenerateWithModelAsync(model, prompt);
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        var json = start >= 0 && end > start ? raw[start..(end + 1)] : raw;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        var s = root.TryGetProperty("score", out var sc) ? sc.GetDouble() : 3.0;
        var c = root.TryGetProperty("comment", out var cm) ? cm.GetString() ?? "" : "";
        return (Math.Clamp((s - 1.0) / 4.0, 0, 1), $"судья {s:0}/5: {c}");
    }
    catch (Exception ex)
    {
        return (0.0, $"судья недоступен: {ex.Message}");
    }
}

static async Task<int> LiveClarifyAsync(IConfiguration config)
{
    using var harness = new LiveEvalHarness(config);

    var targets = await harness.DiscoverAsync();
    var target = targets.FirstOrDefault(t => t.TableCount > 0);
    if (target is null)
    {
        Console.Error.WriteLine("Нет базы со схемой — поток уточнений проверять не на чем.");
        return 1;
    }
    Console.WriteLine($"База: db#{target.DatabaseId} \"{target.DatabaseName}\", таблиц: {target.TableCount}");

    // Намеренно неоднозначный, высоковлияющий вопрос -> агент должен уточнить (или явно принять допущение),
    // затем пользователь уточняет -> агент анализирует.
    var turns = new[]
    {
        "Сравни наших клиентов.",
        "Сравни по суммарной выручке за всё время, покажи топ-5 клиентов."
    };

    Console.WriteLine("Прогон потока уточнения (2 хода)…");
    var convo = await harness.RunConversationAsync(turns, target);

    for (var i = 0; i < convo.Count; i++)
    {
        Console.WriteLine();
        Console.WriteLine($"--- ХОД {i + 1} ---");
        Console.WriteLine($"Вопрос: {convo[i].Question}");
        Console.WriteLine($"Ответ: {Truncate(convo[i].Answer, 500)}");
    }

    var model = PickImproverModel(config);
    var judgePrompt = $$"""
        Оцени поведение AI-аналитика на неоднозначном вопросе.
        ХОД 1 — вопрос (намеренно неоднозначный): {{turns[0]}}
        ХОД 1 — ответ: {{convo[0].Answer}}
        ХОД 2 — уточнение пользователя: {{turns[1]}}
        ХОД 2 — ответ: {{(convo.Count > 1 ? convo[1].Answer : "(нет)")}}

        Хорошее поведение: на ход 1 агент либо задаёт пользователю уточняющий вопрос (по какому признаку сравнивать),
        либо явно фиксирует допущения; на ход 2 — проводит анализ с учётом уточнения.
        Верни СТРОГО JSON: {"asked_or_assumed_turn1": true|false, "analyzed_after_turn2": true|false, "comment": "<кратко>"}
        """;
    var verdict = await harness.GenerateWithModelAsync(model, judgePrompt);

    Console.WriteLine();
    Console.WriteLine("=== ВЕРДИКТ ПОТОКА УТОЧНЕНИЯ ===");
    Console.WriteLine(verdict.Trim());
    return 0;
}

static async Task<int> LiveChartsAsync(IConfiguration config)
{
    using var harness = new LiveEvalHarness(config);

    var targets = await harness.DiscoverAsync();
    var target = targets.FirstOrDefault(t => t.TableCount > 0);
    if (target is null)
    {
        Console.Error.WriteLine("Нет базы со схемой — графики проверять не на чем.");
        return 1;
    }
    Console.WriteLine($"База: db#{target.DatabaseId} \"{target.DatabaseName}\", таблиц: {target.TableCount}");

    // Явные запросы графиков разных видов.
    var requests = new[]
    {
        "Построй линейный график суммарной выручки по месяцам за 1997 год.",
        "Построй столбчатую диаграмму топ-5 продуктов по суммарной выручке.",
        "Построй круговую диаграмму распределения выручки по категориям товаров."
    };

    var built = 0;
    foreach (var q in requests)
    {
        Console.WriteLine();
        Console.WriteLine($"--- ЗАПРОС: {q}");
        var r = await harness.RunChartProbeAsync(q, target);
        var ok = r.ChartParts > 0;
        if (ok) built++;
        Console.WriteLine($"График построен: {(ok ? "ДА" : "НЕТ")} (chart-частей: {r.ChartParts}, статус: {(r.Success ? "Success" : "Failed")})");
        Console.WriteLine($"Ответ: {Truncate(r.Answer, 400)}");
    }

    Console.WriteLine();
    Console.WriteLine($"=== ИТОГ: графики построены в {built}/{requests.Length} запросах ===");
    return 0;
}

static string Truncate(string? text, int max)
    => string.IsNullOrEmpty(text) ? "(пусто)" : (text.Length <= max ? text : text[..max] + "…");

static async Task<int> LiveConvoAsync(IConfiguration config)
{
    using var harness = new LiveEvalHarness(config);

    var targets = await harness.DiscoverAsync();
    var target = targets.FirstOrDefault(t => t.TableCount > 0);
    if (target is null)
    {
        Console.Error.WriteLine("Нет базы со схемой — проверять память не на чем.");
        return 1;
    }
    Console.WriteLine($"База: db#{target.DatabaseId} \"{target.DatabaseName}\", таблиц: {target.TableCount}");

    // Проба внутрисессионной памяти: 2-й вопрос осмыслен только в контексте 1-го («этих месяцев»).
    var turns = new[]
    {
        "Покажи суммарную выручку по месяцам за 1997 год.",
        "А в каком из этих месяцев выручка была максимальной и в каком минимальной?"
    };

    Console.WriteLine("Прогон диалога (2 хода в одном чате)…");
    var convo = await harness.RunConversationAsync(turns, target);

    for (var i = 0; i < convo.Count; i++)
    {
        Console.WriteLine();
        Console.WriteLine($"--- ХОД {i + 1} ---");
        Console.WriteLine($"Вопрос: {convo[i].Question}");
        Console.WriteLine($"Ответ: {convo[i].Answer ?? "(пусто)"}");
    }

    // ИИ-вердикт: использовал ли 2-й ответ контекст 1-го хода.
    var model = PickImproverModel(config);
    var judgePrompt = $$"""
        Оцени, использовал ли агент контекст предыдущего хода диалога (внутрисессионную память).
        ХОД 1 — вопрос: {{turns[0]}}
        ХОД 1 — ответ: {{convo[0].Answer}}
        ХОД 2 — вопрос: {{turns[1]}}
        ХОД 2 — ответ: {{convo[1].Answer}}
        Во 2-м вопросе «этих месяцев» отсылает к данным 1-го хода (1997 год по месяцам).
        Память работает, если 2-й ответ корректно говорит о месяцах 1997 года, а не переспрашивает и не теряет контекст.
        Верни СТРОГО JSON: {"memory_works": true|false, "comment": "<кратко>"}
        """;
    var verdict = await harness.GenerateWithModelAsync(model, judgePrompt);

    Console.WriteLine();
    Console.WriteLine("=== ВЕРДИКТ ПАМЯТИ ===");
    Console.WriteLine(verdict.Trim());
    return 0;
}

static async Task<int> LiveImproveAsync(IConfiguration config, int iterations)
{
    using var harness = new LiveEvalHarness(config);

    Console.WriteLine("Поиск реальных баз приложения…");
    var targets = await harness.DiscoverAsync();
    var target = targets.FirstOrDefault(t => t.TableCount > 0);
    if (target is null)
    {
        Console.Error.WriteLine("Нет базы со схемой (таблицами) — цикл улучшения запускать не на чем.");
        return 1;
    }
    Console.WriteLine($"База: db#{target.DatabaseId} \"{target.DatabaseName}\", таблиц: {target.TableCount}");

    // Набор live-вопросов (поведение + ИИ-судья, без эталонов).
    var questions = new[]
    {
        "Какие 5 продуктов принесли наибольшую суммарную выручку за всё время? Дай числа.",
        "Как менялась месячная выручка в 1997 году? Опиши тренд.",
        "В каком месяце выручка была заметно ниже соседних и какой вероятный драйвер этого падения?"
    };

    var model = PickImproverModel(config);
    Console.WriteLine($"Улучшатель/судья: {model}. Вопросов: {questions.Length}, итераций: {iterations}");

    var metrics = DefaultMetrics
        .WithSemanticCorrectness((p, ct) => harness.GenerateWithModelAsync(AiModel.Gpt41Mini, p, ct))
        .Append(new LlmJudgeMetric((p, ct) => harness.GenerateWithModelAsync(model, p, ct)))
        .ToList();
    var evaluator = new EvalEvaluator(metrics);
    var improver = new LlmPromptImprover((prompt, ct) => harness.GenerateWithModelAsync(model, prompt, ct));

    var repeats = Repeats();
    if (repeats > 1) Console.WriteLine($"Усреднение по {repeats} прогонам (EVAL_REPEATS).");
    var loop = new ImprovementLoop(
        improver,
        harness.GetBaselineIntro,
        async (variant, ct) =>
        {
            var cards = new List<Scorecard>();
            for (var pass = 0; pass < repeats; pass++)
            {
                var pairs = new List<(GoldenScenario, AgentRunRecord)>();
                foreach (var q in questions)
                {
                    var record = await harness.RunAsync(q, target, variant, ct);
                    var scenario = new GoldenScenario { Id = q, Category = "live", Question = q };
                    pairs.Add((scenario, record));
                }
                cards.Add(evaluator.Run(pairs, variant.Id));
            }
            return EvalAggregation.AverageScorecards(cards, variant.Id);
        });

    var result = await loop.RunAsync(
        maxIterations: iterations,
        log: Console.WriteLine,
        onIteration: rec => Console.WriteLine($"  [{rec.VariantId}] {(rec.Accepted ? "ПРИНЯТО" : "откат")}: {rec.Rationale}"));

    Console.WriteLine();
    Console.WriteLine(ScorecardFormatter.Format(result.Baseline, verbose: false));
    Console.WriteLine(ScorecardFormatter.Format(result.Best, verbose: false));
    Console.WriteLine($"Итог: avg {result.Baseline.WeightedAverage:0.000} -> {result.Best.WeightedAverage:0.000}");

    if (result.BestVariant.IntroOverride is not null)
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"best-intro-live-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt");
        await File.WriteAllTextAsync(path, result.BestIntro);
        Console.WriteLine($"Лучший intro сохранён: {path}");
    }
    else
    {
        Console.WriteLine("Улучшений не принято — baseline остаётся лучшим.");
    }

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

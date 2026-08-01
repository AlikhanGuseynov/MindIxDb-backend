using MindIxDb.Evals.Core;
using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Model;

// Консоль прогонов агента на golden-сценариях.
//
// Метрики и цикл авто-улучшения промпта удалены вместе с plan-driven движком:
// они читали Investigation / RunState / PlanHistory, которых больше нет.
// Остался харнесс — воспроизводимый прогон на засеянном SQLite, без живой базы
// и без денег на прод-трафик. Результат оценивается по выводу.

var command = args.Length > 0 ? args[0].ToLowerInvariant() : "run";
var selector = args.Length > 1 ? args[1] : null;

var config = EvalConfig.Load();

if (!EvalConfig.HasAnyAiKey(config))
{
    Console.Error.WriteLine("Не задан ни один ключ LLM (OpenAI:ApiKey / DeepSeek:ApiKey / Gemini:ApiKey).");
    Console.Error.WriteLine("Задай переменные окружения (напр. OpenAI__ApiKey=...) или appsettings.evals.json.");
    return 1;
}

var scenarios = ScenarioLoader.LoadDirectory(ScenarioLoader.DefaultDirectory);

switch (command)
{
    case "list":
        foreach (var item in scenarios)
            Console.WriteLine($"{item.Id}  [{item.Category}]  {item.Question}");
        return 0;

    case "run":
        return await RunAsync(scenarios, selector);

    default:
        Console.Error.WriteLine("Использование: run [scenarioId] | list");
        return 1;
}

async Task<int> RunAsync(List<GoldenScenario> all, string? id)
{
    var selected = id is null
        ? all
        : all.Where(item => item.Id.Contains(id, StringComparison.OrdinalIgnoreCase)).ToList();

    if (selected.Count == 0)
    {
        Console.Error.WriteLine($"Сценарии по фильтру '{id}' не найдены.");
        return 1;
    }

    using var harness = new EvalHarness(config);
    var failures = 0;

    foreach (var scenario in selected)
    {
        Console.WriteLine();
        Console.WriteLine(new string('-', 80));
        Console.WriteLine($"{scenario.Id}  [{scenario.Category}]");
        Console.WriteLine($"Вопрос: {scenario.Question}");

        var record = await harness.RunAsync(scenario, PromptVariant.Baseline);

        Console.WriteLine($"Итераций: {record.Result.Iterations}, вызовов тулов: {record.ToolCallCount}, " +
                          $"время: {record.Duration.TotalSeconds:F1}с");

        foreach (var sql in record.ExecutedSql)
            Console.WriteLine($"  SQL: {sql}");

        Console.WriteLine();
        Console.WriteLine(record.FinalAnswer ?? "(пустой ответ)");

        if (record.Error is not null)
        {
            Console.Error.WriteLine($"ОШИБКА: {record.Error}");
            failures++;
        }
        else if (!record.Result.Success)
        {
            Console.Error.WriteLine($"НЕ ЗАВЕРШЁН: {record.Result.StopReason}");
            failures++;
        }
    }

    Console.WriteLine();
    Console.WriteLine($"Готово: {selected.Count - failures} из {selected.Count} завершились штатно.");

    return failures == 0 ? 0 : 1;
}

using MindIxDb.Evals.Core;
using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Metrics;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Tests.Evals;

/// <summary>
/// E2E-регрессии на golden-сценариях: реальный прогон агента (LLM) против сид-данных + метрики.
/// Пропускаются, если не задан ни один ключ LLM (CI без секретов остаётся зелёным).
/// </summary>
public class GoldenScenarioTests
{
    public static IEnumerable<object[]> Scenarios()
    {
        var dir = ScenarioLoader.DefaultDirectory;
        if (!Directory.Exists(dir))
            yield break;

        foreach (var scenario in ScenarioLoader.LoadDirectory(dir))
            yield return new object[] { scenario.Id };
    }

    [SkippableTheory]
    [MemberData(nameof(Scenarios))]
    public async Task Scenario_passes_metrics(string scenarioId)
    {
        var config = EvalConfig.Load();
        Skip.IfNot(EvalConfig.HasAnyAiKey(config), "Нет ключа LLM — eval-прогон пропущен.");

        var scenario = ScenarioLoader
            .LoadDirectory(ScenarioLoader.DefaultDirectory)
            .Single(s => s.Id == scenarioId);

        using var harness = new EvalHarness(config);
        var record = await harness.RunAsync(scenario, PromptVariant.Baseline);

        var result = new EvalEvaluator().Evaluate(scenario, record);

        Assert.True(result.Pass,
            $"[{scenario.Id}] {result.FailReason}\nОтвет: {result.FinalAnswer}");
    }
}

using MindIxDb.Evals.Core;
using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Tests.Evals;

/// <summary>
/// Единственное сквозное покрытие в репозитории: настоящий прогон агента (реальная
/// LLM) против сид-данных сценария.
///
/// Метрики удалены вместе с plan-driven движком — они читали Investigation и
/// RunState. Остались проверки, не зависящие от устройства движка: ход должен
/// завершиться, ответ быть непустым, а обязательные подстроки — присутствовать.
/// Пропускается без ключа LLM, чтобы CI без секретов оставался зелёным.
/// </summary>
public class GoldenScenarioTests
{
    public static IEnumerable<object[]> Scenarios()
    {
        var directory = ScenarioLoader.DefaultDirectory;
        if (!Directory.Exists(directory))
            yield break;

        foreach (var scenario in ScenarioLoader.LoadDirectory(directory))
            yield return new object[] { scenario.Id };
    }

    [SkippableTheory]
    [MemberData(nameof(Scenarios))]
    public async Task Scenario_completes_and_answers(string scenarioId)
    {
        var config = EvalConfig.Load();
        Skip.IfNot(EvalConfig.HasAnyAiKey(config), "Нет ключа LLM — прогон пропущен.");

        var scenario = ScenarioLoader
            .LoadDirectory(ScenarioLoader.DefaultDirectory)
            .Single(item => item.Id == scenarioId);

        using var harness = new EvalHarness(config);
        var record = await harness.RunAsync(scenario, PromptVariant.Baseline);

        Assert.True(record.Result.Success,
            $"[{scenario.Id}] ход не завершён: {record.Result.StopReason}. {record.Error}");

        Assert.False(string.IsNullOrWhiteSpace(record.FinalAnswer),
            $"[{scenario.Id}] пустой ответ");

        foreach (var expected in scenario.Expected.MustMention)
        {
            Assert.True(
                record.FinalAnswer!.Contains(expected, StringComparison.OrdinalIgnoreCase),
                $"[{scenario.Id}] в ответе нет '{expected}'.\nОтвет: {record.FinalAnswer}");
        }

        foreach (var forbidden in scenario.Expected.MustNotMention)
        {
            Assert.False(
                record.FinalAnswer!.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                $"[{scenario.Id}] в ответе есть запрещённое '{forbidden}'.\nОтвет: {record.FinalAnswer}");
        }
    }
}

using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Metrics;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Improvement;

public sealed class IterationRecord
{
    public required int Iteration { get; init; }
    public required string VariantId { get; init; }
    public required string Rationale { get; init; }
    public required double BaselineAverage { get; init; }
    public required double CandidateAverage { get; init; }
    public required bool Accepted { get; init; }
    public required string Decision { get; init; }
    public required Scorecard Candidate { get; init; }
}

public sealed class LoopResult
{
    public required Scorecard Baseline { get; init; }
    public required Scorecard Best { get; init; }
    public required PromptVariant BestVariant { get; init; }
    public required string BestIntro { get; init; }
    public List<IterationRecord> History { get; init; } = new();
}

/// <summary>
/// Цикл авто-улучшения: baseline -> предложение правки -> прогон -> gate (принять/откатить).
/// Правка принимается только если средняя оценка выросла И нет НОВЫХ провалов (анти-дрейф)
/// И не выросло число critical failures.
/// </summary>
public sealed class ImprovementLoop
{
    private readonly EvalHarness _harness;
    private readonly EvalEvaluator _evaluator;
    private readonly IPromptImprover _improver;
    private readonly IReadOnlyList<GoldenScenario> _scenarios;
    private readonly double _minImprovement;

    public ImprovementLoop(
        EvalHarness harness,
        EvalEvaluator evaluator,
        IPromptImprover improver,
        IReadOnlyList<GoldenScenario> scenarios,
        double minImprovement = 0.01)
    {
        _harness = harness;
        _evaluator = evaluator;
        _improver = improver;
        _scenarios = scenarios;
        _minImprovement = minImprovement;
    }

    public async Task<LoopResult> RunAsync(
        int maxIterations,
        Action<string>? log = null,
        Action<IterationRecord>? onIteration = null,
        CancellationToken ct = default)
    {
        log ??= _ => { };

        var baselineIntro = _harness.GetBaselineIntro();
        var bestVariant = PromptVariant.Baseline; // IntroOverride=null => используется baselineIntro
        var bestIntro = baselineIntro;

        log("Прогон baseline…");
        var baseline = await EvaluateAllAsync(bestVariant, "baseline", ct);
        var best = baseline;
        log($"baseline: avg={best.WeightedAverage:0.000}, passed={best.Passed}/{best.Total}");

        var history = new List<IterationRecord>();

        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            ct.ThrowIfCancellationRequested();

            var failures = best.Results.Where(r => !r.Pass).ToList();
            if (failures.Count == 0)
            {
                log("Провалов нет — улучшать нечего, останавливаюсь.");
                break;
            }

            log($"Итерация {iteration}: запрашиваю правку для {failures.Count} провалов…");
            var proposal = await _improver.ProposeAsync(bestVariant, bestIntro, failures, iteration, ct);

            var candidateVariant = new PromptVariant
            {
                Id = proposal.VariantId,
                IntroOverride = proposal.NewIntro
            };

            var candidate = await EvaluateAllAsync(candidateVariant, proposal.VariantId, ct);
            var (accepted, decision) = Gate(best, candidate);

            var record = new IterationRecord
            {
                Iteration = iteration,
                VariantId = proposal.VariantId,
                Rationale = proposal.Rationale,
                BaselineAverage = best.WeightedAverage,
                CandidateAverage = candidate.WeightedAverage,
                Accepted = accepted,
                Decision = decision,
                Candidate = candidate
            };
            history.Add(record);
            onIteration?.Invoke(record);

            log($"Итерация {iteration}: avg {best.WeightedAverage:0.000} -> {candidate.WeightedAverage:0.000} | {decision}");

            if (accepted)
            {
                best = candidate;
                bestVariant = candidateVariant;
                bestIntro = proposal.NewIntro;
            }
        }

        return new LoopResult
        {
            Baseline = baseline,
            Best = best,
            BestVariant = bestVariant,
            BestIntro = bestIntro,
            History = history
        };
    }

    private (bool Accepted, string Decision) Gate(Scorecard best, Scorecard candidate)
    {
        var newRegressions = best.PassingIds.Except(candidate.PassingIds).ToList();
        if (newRegressions.Count > 0)
            return (false, $"откат: новые провалы [{string.Join(", ", newRegressions)}]");

        if (candidate.CriticalFailureCount > best.CriticalFailureCount)
            return (false, "откат: выросло число critical failures");

        if (candidate.WeightedAverage <= best.WeightedAverage + _minImprovement)
            return (false, "откат: нет значимого роста метрик");

        return (true, "принято");
    }

    private async Task<Scorecard> EvaluateAllAsync(PromptVariant variant, string label, CancellationToken ct)
    {
        var pairs = new List<(GoldenScenario, AgentRunRecord)>();
        foreach (var scenario in _scenarios)
        {
            ct.ThrowIfCancellationRequested();
            var record = await _harness.RunAsync(scenario, variant, ct);
            pairs.Add((scenario, record));
        }
        return _evaluator.Run(pairs, label);
    }
}

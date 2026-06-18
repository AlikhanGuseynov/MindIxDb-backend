using MindIxDb.Evals.Core.Harness;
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
/// Цикл авто-улучшения: baseline -> предложение правки intro -> прогон -> gate (принять/откатить).
/// Не зависит от способа прогона: получает делегаты «как взять baseline intro» и «как прогнать вариант».
/// Поэтому работает и на выдуманных сценариях (EvalHarness), и на реальной базе (LiveEvalHarness).
///
/// Gate принимает правку только если средняя оценка выросла И нет НОВЫХ провалов (анти-дрейф)
/// И не выросло число critical failures.
/// </summary>
public sealed class ImprovementLoop
{
    private readonly IPromptImprover _improver;
    private readonly Func<string> _getBaselineIntro;
    private readonly Func<PromptVariant, CancellationToken, Task<Scorecard>> _evaluateAll;
    private readonly double _minImprovement;
    private readonly double _targetScore;

    public ImprovementLoop(
        IPromptImprover improver,
        Func<string> getBaselineIntro,
        Func<PromptVariant, CancellationToken, Task<Scorecard>> evaluateAll,
        double minImprovement = 0.01,
        double targetScore = 0.85)
    {
        _improver = improver;
        _getBaselineIntro = getBaselineIntro;
        _evaluateAll = evaluateAll;
        _minImprovement = minImprovement;
        _targetScore = targetScore;
    }

    public async Task<LoopResult> RunAsync(
        int maxIterations,
        Action<string>? log = null,
        Action<IterationRecord>? onIteration = null,
        CancellationToken ct = default)
    {
        log ??= _ => { };

        var baselineIntro = _getBaselineIntro();
        var bestVariant = PromptVariant.Baseline; // IntroOverride=null => используется baselineIntro
        var bestIntro = baselineIntro;

        log("Прогон baseline…");
        var baseline = await _evaluateAll(bestVariant, ct);
        var best = baseline;
        log($"baseline: avg={best.WeightedAverage:0.000}, passed={best.Passed}/{best.Total}");

        var history = new List<IterationRecord>();

        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            ct.ThrowIfCancellationRequested();

            // Рычаг B: улучшаем не только провалы, но и «слабые, но прошедшие» (score ниже цели).
            var weak = best.Results
                .Where(r => !r.Pass || r.WeightedScore < _targetScore)
                .OrderBy(r => r.WeightedScore)
                .ToList();
            if (weak.Count == 0)
            {
                log($"Все сценарии достигли цели {_targetScore:0.00} — улучшать нечего, останавливаюсь.");
                break;
            }

            log($"Итерация {iteration}: запрашиваю правку для {weak.Count} слабых сценариев (цель {_targetScore:0.00})…");
            var proposal = await _improver.ProposeAsync(bestVariant, bestIntro, weak, iteration, ct);

            var candidateVariant = new PromptVariant
            {
                Id = proposal.VariantId,
                IntroOverride = proposal.NewIntro
            };

            var candidate = await _evaluateAll(candidateVariant, ct);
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
}

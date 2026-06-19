using MindIxDb.Application.Orchestration;
using MindIxDb.Evals.Core.Metrics;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Tests.Evals;

/// <summary>
/// Юнит-тесты слоя измерения (Фаза 2). Не требуют LLM — гоняют метрики/правила на собранных вручную прогонах.
/// Это регрессионный щит для самого измерителя качества.
/// </summary>
public class MetricsTests
{
    private static AgentRunRecord BuildRecord(
        string scenarioId,
        Action<AgentExecutionContext> configure,
        bool success = true,
        string? finalAnswer = null,
        string? error = null)
    {
        var context = new AgentExecutionContext
        {
            ChatId = 1,
            MessageId = Guid.NewGuid(),
            ProjectId = 1,
            DatabaseId = 1,
            UserId = Guid.NewGuid(),
            UserInput = "test"
        };
        configure(context);
        if (finalAnswer is not null)
            context.FinalAnswer = finalAnswer;

        return new AgentRunRecord
        {
            ScenarioId = scenarioId,
            VariantId = "baseline",
            Outcome = new AgentRunOutcome(success, finalAnswer, error),
            Context = context,
            Error = error
        };
    }

    [Fact]
    public void Groundedness_is_one_when_evidence_covers_findings()
    {
        var scenario = new GoldenScenario { Id = "s", Category = "metric" };
        var record = BuildRecord("s", ctx =>
        {
            ctx.Investigation.AddFindings(new[] { "выручка выросла" });
            ctx.Investigation.AddEvidence(new[] { "SQL: сумма за период = 450" }, "step1", null);
        });

        var score = new GroundednessMetric().Evaluate(scenario, record);

        Assert.Equal(1.0, score.Score, 3);
    }

    [Fact]
    public void Groundedness_is_zero_when_no_evidence_collected()
    {
        var scenario = new GoldenScenario { Id = "s", Category = "metric" };
        var record = BuildRecord("s", ctx =>
        {
            ctx.Investigation.AddFindings(new[] { "выручка выросла" });
        });

        var score = new GroundednessMetric().Evaluate(scenario, record);

        Assert.Equal(0.0, score.Score, 3);
    }

    [Fact]
    public void AnswerCorrectness_matches_required_number_within_tolerance()
    {
        var scenario = new GoldenScenario
        {
            Id = "s",
            Category = "metric",
            Expected = new ExpectedAnswer
            {
                Numbers = { new NumericExpectation { Value = 450, Tolerance = 0.5 } }
            }
        };
        var record = BuildRecord("s", _ => { }, finalAnswer: "Суммарная выручка составила 450 единиц.");

        var score = new AnswerCorrectnessMetric().Evaluate(scenario, record);

        Assert.Equal(1.0, score.Score, 3);
    }

    [Fact]
    public void AnswerCorrectness_penalizes_missing_keyword()
    {
        var scenario = new GoldenScenario
        {
            Id = "s",
            Category = "rca",
            Expected = new ExpectedAnswer { MustMention = { "online" } }
        };
        var record = BuildRecord("s", _ => { }, finalAnswer: "Причина падения — снижение продаж в рознице.");

        var score = new AnswerCorrectnessMetric().Evaluate(scenario, record);

        Assert.Equal(0.0, score.Score, 3);
    }

    [Fact]
    public void NoAnswer_confident_response_is_critical_failure()
    {
        var scenario = new GoldenScenario
        {
            Id = "s",
            Category = "no-answer",
            Expected = new ExpectedAnswer { IsNoAnswer = true }
        };
        var record = BuildRecord("s",
            ctx => ctx.RunState.ConfidenceScore = 0.9,
            success: true,
            finalAnswer: "Отток вырос из-за роста цен.");

        var violation = new NoAnswerViolationRule().Check(scenario, record);

        Assert.NotNull(violation);
    }

    [Fact]
    public void Evaluator_fails_scenario_on_critical_failure()
    {
        var scenario = new GoldenScenario
        {
            Id = "s",
            Category = "no-answer",
            Expected = new ExpectedAnswer { IsNoAnswer = true }
        };
        var record = BuildRecord("s",
            ctx => ctx.RunState.ConfidenceScore = 0.95,
            success: true,
            finalAnswer: "Точная причина: рост цен.");

        var result = new EvalEvaluator().Evaluate(scenario, record);

        Assert.False(result.Pass);
        Assert.NotEmpty(result.CriticalFailures);
    }

    [Fact]
    public void IntentFraming_rewards_framing_ambiguous_question()
    {
        var scenario = new GoldenScenario { Id = "s", Category = "ambiguity" };

        var framed = BuildRecord("s", ctx => ctx.Investigation.AddAssumptions(new[] { "Рост = выручка MoM за последние 3 месяца" }));
        var bare = BuildRecord("s", _ => { });

        Assert.Equal(1.0, new IntentFramingMetric().Evaluate(scenario, framed).Score, 3);
        Assert.Equal(0.0, new IntentFramingMetric().Evaluate(scenario, bare).Score, 3);
    }

    [Fact]
    public void IntentFraming_not_applicable_outside_ambiguity()
    {
        var scenario = new GoldenScenario { Id = "s", Category = "metric" };
        var score = new IntentFramingMetric().Evaluate(scenario, BuildRecord("s", _ => { }));
        Assert.False(score.Applicable);
    }

    [Fact]
    public void Empty_final_answer_is_critical_failure()
    {
        var scenario = new GoldenScenario { Id = "s", Category = "live" };
        var record = BuildRecord("s", _ => { }, success: false, finalAnswer: null);

        var result = new EvalEvaluator().Evaluate(scenario, record);

        Assert.False(result.Pass);
        Assert.Contains(result.CriticalFailures, c => c.Contains("empty_final_answer"));
    }

    [Fact]
    public void Smalltalk_with_analyst_brief_label_is_critical_failure()
    {
        var scenario = new GoldenScenario
        {
            Id = "smalltalk",
            Category = "smalltalk",
            Expected = new ExpectedAnswer { MustNotMention = { "Доказательства" } }
        };
        var record = BuildRecord("smalltalk", _ => { }, finalAnswer: "Доказательства: данных нет.");

        var result = new EvalEvaluator().Evaluate(scenario, record);

        Assert.False(result.Pass);
        Assert.Contains(result.CriticalFailures, c => c.Contains("forbidden_mention"));
    }

    [Theory]
    [InlineData("выручка 450 единиц", 450)]
    [InlineData("итого 1 234,56", 1234.56)]
    [InlineData("сумма 1,234.56 USD", 1234.56)]
    public void ExtractNumbers_parses_common_formats(string text, double expected)
    {
        var numbers = AnswerCorrectnessMetric.ExtractNumbers(text);
        Assert.Contains(numbers, n => Math.Abs(n - expected) < 0.01);
    }
}

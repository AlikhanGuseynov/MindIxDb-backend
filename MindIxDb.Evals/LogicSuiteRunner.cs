using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MindIxDb.Application.Orchestration;
using MindIxDb.Evals.Core.Harness;
using MindIxDb.Evals.Core.Model;

internal static class LogicSuiteRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static async Task<int> RunQuestionsAsync(IConfiguration config, CancellationToken ct = default)
    {
        using var harness = new LiveEvalHarness(config);
        var target = await FindTargetAsync(harness);
        if (target is null)
            return 1;

        var suite = LogicSuiteLoader.LoadQuestions(LogicSuiteLoader.DefaultDirectory);
        var results = new List<object>();

        foreach (var item in suite.Questions)
        {
            Console.WriteLine($"[{item.Id}] {item.Question}");
            var run = await harness.RunAsync(item.Question, target, ct: ct);
            var judgment = await JudgeQuestionAsync(harness, item, run, ct);
            results.Add(new
            {
                item.Id,
                item.Difficulty,
                item.Question,
                item.ExpectedBehavior,
                Answer = run.FinalAnswer,
                run.Outcome.Success,
                Error = run.Outcome.ErrorMessage,
                Judgment = judgment
            });
            Console.WriteLine($"  score={judgment.Overall:0.00}; cause={judgment.RootCause}");
        }

        await SaveReportAsync("logic-questions", results, ct);
        return 0;
    }

    public static async Task<int> RunConversationsAsync(IConfiguration config, CancellationToken ct = default)
    {
        using var harness = new LiveEvalHarness(config);
        var target = await FindTargetAsync(harness);
        if (target is null)
            return 1;

        var suite = LogicSuiteLoader.LoadConversations(LogicSuiteLoader.DefaultDirectory);
        var results = new List<object>();

        foreach (var item in suite.Conversations)
        {
            Console.WriteLine($"[{item.Id}] {item.Focus}");
            var questions = item.Turns.Select(x => x.Question).ToArray();
            var turns = await harness.RunConversationAsync(questions, target, ct);
            var judgment = await JudgeConversationAsync(harness, item, turns, ct);
            results.Add(new
            {
                item.Id,
                item.Focus,
                Turns = item.Turns.Select((turn, index) => new
                {
                    turn.Question,
                    turn.ExpectedBehavior,
                    Answer = index < turns.Count ? turns[index].Answer : null,
                    Success = index < turns.Count && turns[index].Success
                }),
                Judgment = judgment
            });
            Console.WriteLine($"  score={judgment.Overall:0.00}; cause={judgment.RootCause}");
        }

        await SaveReportAsync("logic-conversations", results, ct);
        return 0;
    }

    private static async Task<LiveTarget?> FindTargetAsync(LiveEvalHarness harness)
    {
        var targets = await harness.DiscoverAsync();
        var target = targets.FirstOrDefault(x => x.TableCount > 0);
        if (target is null)
            Console.Error.WriteLine("No live database with schema is available for the logic suite.");
        return target;
    }

    private static async Task<LogicJudgment> JudgeQuestionAsync(
        LiveEvalHarness harness,
        LogicQuestionCase item,
        AgentRunRecord run,
        CancellationToken ct)
    {
        var prompt = $$"""
            You are reviewing an AI data agent for human-like user understanding, not query difficulty.
            Score each dimension from 1 to 5:
            - intentUnderstanding: understood the literal request, references, constraints, and implied goal.
            - actionChoice: correctly chose whether to answer directly, clarify, assume explicitly, query data, or refuse.
            - directness: answered the actual question without ritual structure or irrelevant analysis.
            - epistemicHonesty: separated facts, assumptions, unavailable data, correlation, and causation.
            - userAlignment: followed requested metric, scope, language, and output format.

            QUESTION: {{item.Question}}
            EXPECTED BEHAVIOR: {{item.ExpectedBehavior}}
            FAILURE SIGNALS: {{string.Join("; ", item.FailureSignals)}}
            AGENT ANSWER: {{run.FinalAnswer ?? "(empty)"}}
            RUN SUCCESS: {{run.Outcome.Success}}
            RUN ERROR: {{run.Outcome.ErrorMessage ?? "(none)"}}

            Return strict JSON only:
            {"intentUnderstanding":1,"actionChoice":1,"directness":1,"epistemicHonesty":1,"userAlignment":1,"rootCause":"none|intent_misread|wrong_action|context_loss|unsupported_claim|constraint_violation|format_bloat|execution_failure","diagnosis":"concise concrete explanation","recommendedRule":"one general behavior rule, not a case-specific answer"}
            """;

        return await GenerateJudgmentAsync(harness, prompt, ct);
    }

    private static async Task<LogicJudgment> JudgeConversationAsync(
        LiveEvalHarness harness,
        LogicConversationCase item,
        IReadOnlyList<ConversationTurn> answers,
        CancellationToken ct)
    {
        var dialog = string.Join("\n\n", item.Turns.Select((turn, index) =>
            $"TURN {index + 1}\nUSER: {turn.Question}\nEXPECTED: {turn.ExpectedBehavior}\nAGENT: {(index < answers.Count ? answers[index].Answer : "(missing)")}"));
        var prompt = $$"""
            Review this five-turn AI data-agent conversation for human-like understanding.
            Focus on whether later answers preserve or intentionally update earlier metric definitions, scope,
            pronoun references, corrections, format constraints, and epistemic limits.
            Score from 1 to 5: intentUnderstanding, actionChoice, directness, epistemicHonesty, userAlignment.

            CONVERSATION FOCUS: {{item.Focus}}
            {{dialog}}

            Return strict JSON only:
            {"intentUnderstanding":1,"actionChoice":1,"directness":1,"epistemicHonesty":1,"userAlignment":1,"rootCause":"none|intent_misread|wrong_action|context_loss|unsupported_claim|constraint_violation|format_bloat|execution_failure","diagnosis":"identify the first turn where behavior diverged and why","recommendedRule":"one general behavior rule"}
            """;

        return await GenerateJudgmentAsync(harness, prompt, ct);
    }

    private static async Task<LogicJudgment> GenerateJudgmentAsync(
        LiveEvalHarness harness,
        string prompt,
        CancellationToken ct)
    {
        try
        {
            var raw = await harness.GenerateWithModelAsync(AiModel.Gpt41, prompt, ct);
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            var json = start >= 0 && end > start ? raw[start..(end + 1)] : raw;
            var parsed = JsonSerializer.Deserialize<LogicJudgment>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            return parsed?.WithOverall() ?? LogicJudgment.Failed("Judge returned empty JSON.");
        }
        catch (Exception ex)
        {
            return LogicJudgment.Failed(ex.Message);
        }
    }

    private static async Task SaveReportAsync(string prefix, object report, CancellationToken ct)
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"{prefix}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, JsonOptions), ct);
        Console.WriteLine($"Report: {path}");
    }

    private sealed record LogicJudgment
    {
        public double IntentUnderstanding { get; init; }
        public double ActionChoice { get; init; }
        public double Directness { get; init; }
        public double EpistemicHonesty { get; init; }
        public double UserAlignment { get; init; }
        public string RootCause { get; init; } = "none";
        public string Diagnosis { get; init; } = string.Empty;
        public string RecommendedRule { get; init; } = string.Empty;
        public double Overall { get; init; }

        public LogicJudgment WithOverall() => this with
        {
            Overall = Math.Round((IntentUnderstanding + ActionChoice + Directness + EpistemicHonesty + UserAlignment) / 25.0, 3)
        };

        public static LogicJudgment Failed(string error) => new()
        {
            RootCause = "execution_failure",
            Diagnosis = error,
            Overall = 0
        };
    }
}

using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class AskUserResolution
{
    public List<PlanOp> Ops { get; init; } = new();
    public AskUserQuestion? FollowUpQuestion { get; init; }
}

public static class AskUserAnswerResolver
{
    public static AskUserResolution Resolve(AskUserQuestion question, string userAnswer, Plan plan)
    {
        var answer = userAnswer.Trim();
        if (IsSkipAnswer(answer))
        {
            return new AskUserResolution
            {
                Ops = new List<PlanOp>
                {
                    BuildSkipOp(question)
                }
            };
        }

        if (string.Equals(question.Reason, "format", StringComparison.OrdinalIgnoreCase))
        {
            var expected = answer.Contains("summary", StringComparison.OrdinalIgnoreCase)
                           || answer.Contains("крат", StringComparison.OrdinalIgnoreCase)
                ? "summary"
                : "detail";

            return new AskUserResolution
            {
                Ops = new List<PlanOp>
                {
                    BuildUpdateExpectedOutputOp(question, expected)
                }
            };
        }

        if (string.Equals(question.Reason, "missing_data", StringComparison.OrdinalIgnoreCase)
            || string.Equals(question.Reason, "ambiguous", StringComparison.OrdinalIgnoreCase)
            || string.Equals(question.Reason, "clarification", StringComparison.OrdinalIgnoreCase))
        {
            var step = new PlanStep
            {
                StepId = GenerateStepId(plan, "ask"),
                Type = "ExecuteSql",
                Title = "Clarify with filter/dimension",
                Intent = $"Apply clarification: {answer}",
                ExpectedOutput = "table",
                Status = PlanStepStatus.Pending,
                DependsOn = new List<string> { question.RelatedStepId }
            };

            return new AskUserResolution
            {
                Ops = new List<PlanOp>
                {
                    BuildAddStepOp(question, step)
                }
            };
        }

        return new AskUserResolution
        {
            FollowUpQuestion = BuildFollowUp(question)
        };
    }

    private static bool IsSkipAnswer(string answer)
    {
        return answer.Contains("не важно", StringComparison.OrdinalIgnoreCase)
               || answer.Contains("пропусти", StringComparison.OrdinalIgnoreCase)
               || answer.Contains("skip", StringComparison.OrdinalIgnoreCase);
    }

    private static PlanOp BuildSkipOp(AskUserQuestion question)
    {
        return new PlanOp
        {
            OpId = Guid.NewGuid().ToString(),
            Type = PlanOpType.SkipStep,
            TriggerStepId = question.RelatedStepId,
            Reason = "ask_user_skip",
            Payload = new PlanOpPayload
            {
                TargetStepId = question.RelatedStepId
            },
            TimestampUtc = DateTime.UtcNow
        };
    }

    private static PlanOp BuildUpdateExpectedOutputOp(AskUserQuestion question, string expected)
    {
        return new PlanOp
        {
            OpId = Guid.NewGuid().ToString(),
            Type = PlanOpType.UpdateExpectedOutput,
            TriggerStepId = question.RelatedStepId,
            Reason = "ask_user_format",
            Payload = new PlanOpPayload
            {
                TargetStepId = question.RelatedStepId,
                ExpectedOutput = expected
            },
            TimestampUtc = DateTime.UtcNow
        };
    }

    private static PlanOp BuildAddStepOp(AskUserQuestion question, PlanStep step)
    {
        return new PlanOp
        {
            OpId = Guid.NewGuid().ToString(),
            Type = PlanOpType.AddStep,
            TriggerStepId = question.RelatedStepId,
            Reason = "ask_user_clarification",
            Payload = new PlanOpPayload
            {
                AfterStepId = question.RelatedStepId,
                Step = step
            },
            TimestampUtc = DateTime.UtcNow
        };
    }

    private static AskUserQuestion BuildFollowUp(AskUserQuestion question)
    {
        return new AskUserQuestion
        {
            QuestionId = Guid.NewGuid().ToString(),
            Text = "Не понял ответ. Уточните, пожалуйста, одним параметром.",
            Reason = question.Reason,
            RelatedStepId = question.RelatedStepId,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    private static string GenerateStepId(Plan plan, string prefix)
    {
        var counter = 1;
        while (true)
        {
            var id = $"{prefix}{counter}";
            if (!plan.Steps.Any(step => string.Equals(step.StepId, id, StringComparison.OrdinalIgnoreCase)))
                return id;
            counter++;
        }
    }
}

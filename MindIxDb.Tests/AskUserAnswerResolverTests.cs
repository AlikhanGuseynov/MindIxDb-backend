using MindIxDb.Application.Agents;
using MindixDb.Domain.Agents;
using Xunit;

public class AskUserAnswerResolverTests
{
    [Fact]
    public void Resolve_ReturnsSkipOp_OnSkipAnswer()
    {
        var question = new AskUserQuestion
        {
            QuestionId = "q1",
            Text = "skip?",
            Reason = "clarification",
            RelatedStepId = "s1",
            CreatedAtUtc = DateTime.UtcNow
        };

        var plan = new Plan
        {
            Steps = new List<PlanStep>
            {
                new()
                {
                    StepId = "s1",
                    Type = "ExecuteSql",
                    Title = "Step",
                    Intent = "Step",
                    ExpectedOutput = "table",
                    Status = PlanStepStatus.Pending
                }
            }
        };

        var resolution = AskUserAnswerResolver.Resolve(question, "не важно", plan);

        Assert.Contains(resolution.Ops, op => op.Type == PlanOpType.SkipStep);
    }

    [Fact]
    public void Resolve_ReturnsUpdateExpectedOutput_OnFormatAnswer()
    {
        var question = new AskUserQuestion
        {
            QuestionId = "q1",
            Text = "format?",
            Reason = "format",
            RelatedStepId = "s1",
            CreatedAtUtc = DateTime.UtcNow
        };

        var plan = new Plan
        {
            Steps = new List<PlanStep>
            {
                new()
                {
                    StepId = "s1",
                    Type = "ExecuteSql",
                    Title = "Step",
                    Intent = "Step",
                    ExpectedOutput = "table",
                    Status = PlanStepStatus.Pending
                }
            }
        };

        var resolution = AskUserAnswerResolver.Resolve(question, "summary", plan);

        Assert.Contains(resolution.Ops, op => op.Type == PlanOpType.UpdateExpectedOutput);
    }
}

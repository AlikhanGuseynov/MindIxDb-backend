using MindixDb.Application.Agents;
using MindixDb.Domain.Agents;
using Xunit;

public class FinalCheckEvaluatorTests
{
    [Fact]
    public void Evaluate_ReturnsComplete_WhenAllCriteriaMet()
    {
        var goal = new Goal { Text = "Answer user question" };
        var criteria = new DoneCriteria { Items = new List<string> { "Answer user question" } };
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
                    Status = PlanStepStatus.Done
                }
            }
        };
        var history = new PlanHistory();
        var results = new List<StepResultV2>
        {
            new()
            {
                StepId = "s1",
                RowCount = 10,
                Schema = new List<StepResultColumnSchema> { new() { Name = "answer", Type = "text" } },
                QualityFlags = new List<StepResultQualityFlag>(),
                DataVolume = StepResultDataVolume.Small,
                LlmPayload = new StepResultLlmPayload { KeyFindings = new List<string> { "Answer user question" } }
            }
        };

        var finalCheck = FinalCheckEvaluator.Evaluate(goal, criteria, plan, history, results);

        Assert.Equal(FinalCheckStatus.Complete, finalCheck.Status);
        Assert.Empty(finalCheck.IncompleteCriteria);
    }
}

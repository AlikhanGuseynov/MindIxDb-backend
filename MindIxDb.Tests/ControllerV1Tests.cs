using MindIxDb.Application.Agents;
using MindixDb.Domain.Agents;
using Xunit;

public class ControllerV1Tests
{
    [Fact]
    public void Decide_ReturnsAskUser_OnAmbiguousFlag()
    {
        var controller = new ControllerV1();
        var input = BuildInput(new StepResultV2
        {
            RowCount = 10,
            Schema = new List<StepResultColumnSchema> { new() { Name = "value", Type = "numeric" } },
            QualityFlags = new List<StepResultQualityFlag> { StepResultQualityFlag.Ambiguous },
            DataVolume = StepResultDataVolume.Small
        });

        var decision = controller.Decide(input);

        Assert.Equal(ControllerDecisionType.AskUser, decision.Decision);
    }

    [Fact]
    public void Decide_ReturnsReplan_OnWeakSignal()
    {
        var controller = new ControllerV1();
        var input = BuildInput(new StepResultV2
        {
            RowCount = 3,
            Schema = new List<StepResultColumnSchema> { new() { Name = "value", Type = "numeric" } },
            QualityFlags = new List<StepResultQualityFlag> { StepResultQualityFlag.WeakSignal },
            DataVolume = StepResultDataVolume.Small
        });

        var decision = controller.Decide(input);

        Assert.Equal(ControllerDecisionType.Replan, decision.Decision);
    }

    [Fact]
    public void Decide_ReturnsStop_WhenCriteriaCompleted()
    {
        var controller = new ControllerV1();
        var input = BuildInput(new StepResultV2
        {
            RowCount = 10,
            Schema = new List<StepResultColumnSchema> { new() { Name = "revenue", Type = "numeric" } },
            QualityFlags = new List<StepResultQualityFlag>(),
            DataVolume = StepResultDataVolume.Small,
            LlmPayload = new StepResultLlmPayload
            {
                KeyFindings = new List<string> { "Ответить на вопрос пользователя" }
            }
        });

        input.DoneCriteria.Items = new List<string>
        {
            "Ответить на вопрос пользователя"
        };

        var decision = controller.Decide(input);

        Assert.Equal(ControllerDecisionType.Stop, decision.Decision);
    }

    [Fact]
    public void Decide_ReturnsContinue_ByDefault()
    {
        var controller = new ControllerV1();
        var input = BuildInput(new StepResultV2
        {
            RowCount = 10,
            Schema = new List<StepResultColumnSchema> { new() { Name = "value", Type = "numeric" } },
            QualityFlags = new List<StepResultQualityFlag>(),
            DataVolume = StepResultDataVolume.Small
        });

        var decision = controller.Decide(input);

        Assert.Equal(ControllerDecisionType.Continue, decision.Decision);
    }

    private static ControllerInput BuildInput(StepResultV2 result)
    {
        return new ControllerInput
        {
            Goal = new Goal { Text = "Ответить на вопрос пользователя" },
            DoneCriteria = new DoneCriteria
            {
                Items = new List<string>
                {
                    "Ответить на вопрос пользователя",
                    "Указать ключевые показатели"
                }
            },
            Plan = new Plan
            {
                Steps = new List<PlanStep>
                {
                    new()
                    {
                        StepId = "s1",
                        Type = "ExecuteSql",
                        Title = "Fetch",
                        Intent = "Fetch",
                        ExpectedOutput = "table",
                        Status = PlanStepStatus.Done
                    }
                }
            },
            LastStepResult = result
        };
    }
}

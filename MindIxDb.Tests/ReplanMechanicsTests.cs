using MindixDb.Application.Agents;
using MindixDb.Domain.Agents;
using Xunit;

public class ReplanMechanicsTests
{
    [Fact]
    public void PlanMutator_AddStep_InsertsAfterTarget()
    {
        var plan = new Plan
        {
            Steps = new List<PlanStep>
            {
                new()
                {
                    StepId = "s1",
                    Type = "ExecuteSql",
                    Title = "One",
                    Intent = "One",
                    ExpectedOutput = "table",
                    Status = PlanStepStatus.Pending
                },
                new()
                {
                    StepId = "s2",
                    Type = "Summarize",
                    Title = "Two",
                    Intent = "Two",
                    ExpectedOutput = "text",
                    Status = PlanStepStatus.Pending
                }
            }
        };

        var op = new PlanOp
        {
            OpId = Guid.NewGuid().ToString(),
            Type = PlanOpType.AddStep,
            TriggerStepId = "s1",
            Reason = "weakSignal",
            Payload = new PlanOpPayload
            {
                AfterStepId = "s1",
                Step = new PlanStep
                {
                    StepId = "s1a",
                    Type = "Explain",
                    Title = "Explain",
                    Intent = "Explain",
                    ExpectedOutput = "text",
                    Status = PlanStepStatus.Pending
                }
            },
            TimestampUtc = DateTime.UtcNow
        };

        var result = PlanMutator.Apply(plan, op);

        Assert.NotNull(result.UpdatedPlan);
        Assert.Equal("s1a", result.UpdatedPlan!.Steps[1].StepId);
    }

    [Fact]
    public void PlanMutator_SkipStep_FailsWithDependents()
    {
        var plan = new Plan
        {
            Steps = new List<PlanStep>
            {
                new()
                {
                    StepId = "s1",
                    Type = "ExecuteSql",
                    Title = "One",
                    Intent = "One",
                    ExpectedOutput = "table",
                    Status = PlanStepStatus.Pending
                },
                new()
                {
                    StepId = "s2",
                    Type = "Explain",
                    Title = "Two",
                    Intent = "Two",
                    ExpectedOutput = "text",
                    Status = PlanStepStatus.Pending,
                    DependsOn = new List<string> { "s1" }
                }
            }
        };

        var op = new PlanOp
        {
            OpId = Guid.NewGuid().ToString(),
            Type = PlanOpType.SkipStep,
            TriggerStepId = "s1",
            Reason = "redundant",
            Payload = new PlanOpPayload
            {
                TargetStepId = "s1"
            },
            TimestampUtc = DateTime.UtcNow
        };

        var result = PlanMutator.Apply(plan, op);

        Assert.NotNull(result.Error);
    }

    [Fact]
    public void ReplanStrategyV1_AddsDrillDownOnWeakSignal()
    {
        var plan = new Plan
        {
            Steps = new List<PlanStep>
            {
                new()
                {
                    StepId = "s1",
                    Type = "ExecuteSql",
                    Title = "One",
                    Intent = "One",
                    ExpectedOutput = "table",
                    Status = PlanStepStatus.Pending
                }
            }
        };

        var decision = new ControllerDecision
        {
            Decision = ControllerDecisionType.Replan,
            TriggerStepId = "s1",
            Reason = "weak"
        };

        var result = new StepResultV2
        {
            RowCount = 3,
            Schema = new List<StepResultColumnSchema>(),
            QualityFlags = new List<StepResultQualityFlag> { StepResultQualityFlag.WeakSignal },
            DataVolume = StepResultDataVolume.Small
        };

        var ops = ReplanStrategyV1.BuildOps(decision, result, plan);

        Assert.Contains(ops, op => op.Type == PlanOpType.AddStep);
    }
}

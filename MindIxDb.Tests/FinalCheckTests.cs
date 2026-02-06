using MindIxDb.Application.Orchestration;
using Xunit;

public class FinalCheckTests
{
    [Fact]
    public void Evaluate_Complete_WhenAllRequiredSatisfied()
    {
        var svc = new AgentFinalCheckService();
        var state = StateWith(new[]
        {
            new AgentDoneCriteria("a", DoneCriteriaType.AnsweredUserQuestion, null, true, DoneCriteriaStatus.Satisfied, null, Array.Empty<string>())
        });

        var check = svc.Evaluate(state);

        Assert.Equal(FinalCheckStatus.Complete, check.Status);
    }

    [Fact]
    public void Evaluate_Partial_WhenRequiredMissing()
    {
        var svc = new AgentFinalCheckService();
        var state = StateWith(new[]
        {
            new AgentDoneCriteria("a", DoneCriteriaType.AnsweredUserQuestion, null, true, DoneCriteriaStatus.Pending, null, Array.Empty<string>())
        });

        var check = svc.Evaluate(state);

        Assert.Equal(FinalCheckStatus.Partial, check.Status);
    }

    [Fact]
    public void Evaluate_Blocked_WhenRequiredBlocked()
    {
        var svc = new AgentFinalCheckService();
        var state = StateWith(new[]
        {
            new AgentDoneCriteria("a", DoneCriteriaType.UserInputRequired, null, true, DoneCriteriaStatus.Blocked, null, Array.Empty<string>())
        });

        var check = svc.Evaluate(state);

        Assert.Equal(FinalCheckStatus.Blocked, check.Status);
    }

    private static AgentExecutionState StateWith(IEnumerable<AgentDoneCriteria> criteria)
    {
        return new AgentExecutionState
        {
            Goal = new AgentGoal("g", 1, Guid.NewGuid(), "q", "q", DateTime.UtcNow, "system"),
            DoneCriteria = criteria.ToList(),
            Plan = new AgentPlan("p", 1, AgentPlanStatus.Active, DateTime.UtcNow, DateTime.UtcNow, Array.Empty<string>(), null),
            Steps = new(),
            StepResults = new()
        };
    }
}

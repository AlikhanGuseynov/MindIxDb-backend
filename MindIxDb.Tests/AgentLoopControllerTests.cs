using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using MindIxDb.Application.Orchestration;
using Xunit;

public class AgentLoopControllerTests
{
    [Fact]
    public async Task Decide_Stop_WhenDoneCriteriaMet()
    {
        var controller = new AgentLoopController();
        var state = BuildState();
        state.DoneCriteria = new List<AgentDoneCriteria>
        {
            new("c1", DoneCriteriaType.AnsweredUserQuestion, null, true, DoneCriteriaStatus.Satisfied, DateTime.UtcNow, Array.Empty<string>())
        };

        var decision = await controller.DecideAsync(state, null, false, false, false, 20, 1, null, CancellationToken.None);

        Assert.Equal(ControllerDecisionType.Stop, decision.Decision);
    }

    [Fact]
    public async Task Decide_Stop_OnError_WhenReplanDisabled()
    {
        var controller = new AgentLoopController();
        var state = BuildState();
        var last = new AgentLoopStepResult("s1", "ExecuteSql", AgentStepResultStatus.Failed, "err", null, new[] { "ERROR" }, null, null, DateTime.UtcNow);

        var decision = await controller.DecideAsync(state, last, false, false, false, 20, 1, null, CancellationToken.None);

        Assert.Equal(ControllerDecisionType.Stop, decision.Decision);
    }

    [Fact]
    public async Task Decide_Replan_OnAmbiguous_WhenEnabled()
    {
        var controller = new AgentLoopController();
        var state = BuildState();
        var last = new AgentLoopStepResult("s1", "Explain", AgentStepResultStatus.Success, "maybe", null, new[] { "AMBIGUOUS_RESULT" }, null, null, DateTime.UtcNow);

        var decision = await controller.DecideAsync(state, last, true, false, false, 20, 1, null, CancellationToken.None);

        Assert.Equal(ControllerDecisionType.Replan, decision.Decision);
    }

    [Fact]
    public async Task Decide_Continue_OnEmptyResult_WhenPendingExists()
    {
        var controller = new AgentLoopController();
        var state = BuildState();
        var last = new AgentLoopStepResult("s1", "ExecuteSql", AgentStepResultStatus.Success, null, null, new[] { "EMPTY_RESULT" }, null, null, DateTime.UtcNow);

        var decision = await controller.DecideAsync(state, last, false, false, false, 20, 1, null, CancellationToken.None);

        Assert.Equal(ControllerDecisionType.Continue, decision.Decision);
    }


    [Fact]
    public async Task Decide_Replan_OnLowConfidence_WhenEnabled()
    {
        var controller = new AgentLoopController();
        var state = BuildState();
        var last = new AgentLoopStepResult("s1", "Summarize", AgentStepResultStatus.Success, "low", null, new[] { "LOW_CONFIDENCE" }, null, null, DateTime.UtcNow);

        var decision = await controller.DecideAsync(state, last, true, false, false, 20, 1, null, CancellationToken.None);

        Assert.Equal(ControllerDecisionType.Replan, decision.Decision);
    }
    private static AgentExecutionState BuildState()
    {
        return new AgentExecutionState
        {
            Goal = new AgentGoal("g", 1, Guid.NewGuid(), "q", "q", DateTime.UtcNow, "system"),
            DoneCriteria = new List<AgentDoneCriteria>
            {
                new("c1", DoneCriteriaType.AnsweredUserQuestion, null, true, DoneCriteriaStatus.Pending, null, Array.Empty<string>())
            },
            Plan = new AgentPlan("p", 1, AgentPlanStatus.Active, DateTime.UtcNow, DateTime.UtcNow, new[] { "s1" }, "s1"),
            Steps = new Dictionary<string, AgentPlanStep>
            {
                ["s1"] = new("s1", "ExecuteSql", JsonDocument.Parse("{}").RootElement, null, Array.Empty<string>(), AgentPlanStepStatus.Pending,0,null,null,null)
            }
        };
    }
}

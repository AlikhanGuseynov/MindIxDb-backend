using MindIxDb.Application.Orchestration;
using Xunit;

public class PersistenceTransitionTests
{
    [Fact]
    public void ApplyDecision_AskUser_PausesPlanAndAttachesQuestion()
    {
        var mutator = new AgentStateMutator();
        var state = BuildState(AgentPlanStatus.Active);
        var payload = new AskUserPayload("corr", AskUserMode.Blocking, "Need input", "ctx", "s1");
        var decision = new AgentControllerDecision(Guid.NewGuid(), "s1", ControllerDecisionType.AskUser,
            new[] { "missing_user_input" }, Array.Empty<ReplanOperation>(), payload, DateTime.UtcNow, "HARD_RULE");

        var next = mutator.ApplyDecision(state, decision);

        Assert.Equal(AgentPlanStatus.Paused, next.Plan.Status);
        Assert.NotNull(next.PendingQuestion);
        Assert.Equal("corr", next.PendingQuestion!.CorrelationId);
    }

    [Fact]
    public void ApplyDecision_Stop_CompletesPlan()
    {
        var mutator = new AgentStateMutator();
        var state = BuildState(AgentPlanStatus.Active);
        var decision = new AgentControllerDecision(Guid.NewGuid(), "s1", ControllerDecisionType.Stop,
            new[] { "required_criteria_satisfied" }, Array.Empty<ReplanOperation>(), null, DateTime.UtcNow, "HARD_RULE");

        var next = mutator.ApplyDecision(state, decision);

        Assert.Equal(AgentPlanStatus.Completed, next.Plan.Status);
    }

    private static AgentExecutionState BuildState(AgentPlanStatus status)
    {
        var now = DateTime.UtcNow;
        return new AgentExecutionState
        {
            Goal = new AgentGoal("g", 1, Guid.NewGuid(), "q", "q", now, "system"),
            Plan = new AgentPlan("p", 1, status, now, now, new[] { "s1" }, "s1"),
            Steps = new Dictionary<string, AgentPlanStep>
            {
                ["s1"] = new AgentPlanStep("s1", "Explain", System.Text.Json.JsonSerializer.SerializeToElement(new { }), null,
                    Array.Empty<string>(), AgentPlanStepStatus.Pending, 0, null, null, null)
            }
        };
    }
}

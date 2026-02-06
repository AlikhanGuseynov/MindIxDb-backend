using System.Text.Json;
using MindIxDb.Application.Orchestration;
using Xunit;

public class ReplanApplierTests
{
    [Fact]
    public void Apply_ReplanOps_AddReplaceSkipUpdateExpectedOutput()
    {
        var applier = new ReplanApplier();
        using var addDoc = JsonDocument.Parse("""
            {"stepId":"s3","type":"Explain","args":{"sourceStepId":"s1"},"dependsOn":["s1"]}
            """);
        using var replDoc = JsonDocument.Parse("""
            {"stepId":"s2","type":"Summarize","args":{"use":["s1"]},"dependsOn":["s1"]}
            """);
        using var expectedDoc = JsonDocument.Parse("{\"shape\":\"strict\"}");

        var state = new AgentExecutionState
        {
            Goal = new AgentGoal("g1", 1, Guid.NewGuid(), "q", "q", DateTime.UtcNow, "system"),
            DoneCriteria = new(),
            Plan = new AgentPlan("p1", 1, AgentPlanStatus.Active, DateTime.UtcNow, DateTime.UtcNow, new[] { "s1", "s2" }, "s1"),
            Steps = new Dictionary<string, AgentPlanStep>
            {
                ["s1"] = new("s1", "ExecuteSql", JsonDocument.Parse("{}").RootElement, null, Array.Empty<string>(), AgentPlanStepStatus.Pending,0,null,null,null),
                ["s2"] = new("s2", "Explain", JsonDocument.Parse("{}").RootElement, null, Array.Empty<string>(), AgentPlanStepStatus.Pending,0,null,null,null)
            }
        };

        var ops = new List<ReplanOperation>
        {
            new(PlanOpType.AddStep, "s3", null, addDoc.RootElement, null, "ADD", "add"),
            new(PlanOpType.ReplaceStep, "s2", "s2", replDoc.RootElement, null, "REPLACE", "replace"),
            new(PlanOpType.SkipStep, "s1", "s1", null, null, "SKIP", "skip"),
            new(PlanOpType.UpdateExpectedOutput, "s2", "s2", null, expectedDoc.RootElement, "UPD", "update")
        };

        var (newState, history) = applier.Apply(state, ops, "s1", 1);

        Assert.Contains("s3", newState.Steps.Keys);
        Assert.Equal("Summarize", newState.Steps["s2"].Type);
        Assert.Equal(AgentPlanStepStatus.Skipped, newState.Steps["s1"].Status);
        Assert.NotNull(newState.Steps["s2"].ExpectedOutput);
        Assert.Equal(4, history.Count);
        Assert.Equal(5, newState.Plan.Version);
    }

    [Fact]
    public void Apply_Throws_OnVersionMismatch()
    {
        var applier = new ReplanApplier();
        var state = new AgentExecutionState
        {
            Goal = new AgentGoal("g1", 1, Guid.NewGuid(), "q", "q", DateTime.UtcNow, "system"),
            DoneCriteria = new(),
            Plan = new AgentPlan("p1", 2, AgentPlanStatus.Active, DateTime.UtcNow, DateTime.UtcNow, Array.Empty<string>(), null),
            Steps = new()
        };

        Assert.Throws<Exception>(() => applier.Apply(state, Array.Empty<ReplanOperation>(), null, 1));
    }

}

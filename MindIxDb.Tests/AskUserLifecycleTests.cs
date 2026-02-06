using MindIxDb.Application.Orchestration;
using Xunit;

public class AskUserLifecycleTests
{
    [Fact]
    public async Task Resume_UnpausesState_AndStoresUserInput()
    {
        var messageId = Guid.NewGuid();
        var store = new InMemoryAgentStore();
        var state = new AgentExecutionState
        {
            Goal = new AgentGoal("g", 1, messageId, "q", "q", DateTime.UtcNow, "system"),
            DoneCriteria = new(),
            Plan = new AgentPlan("p", 1, AgentPlanStatus.Paused, DateTime.UtcNow, DateTime.UtcNow, Array.Empty<string>(), null),
            PendingQuestion = new AskUserPayload("c1", AskUserMode.Blocking, "question", null, null)
        };
        await store.SaveAsync(messageId, 1, state, CancellationToken.None);

        var svc = new AgentLoopResumeService(store);
        var resumed = await svc.ResumeAsync(messageId, "user input", CancellationToken.None);

        Assert.NotNull(resumed);
        Assert.Equal(AgentPlanStatus.Active, resumed!.Plan.Status);
        Assert.Null(resumed.PendingQuestion);
        Assert.Contains("user input", resumed.ResumeInputs);
    }


    [Fact]
    public async Task Resume_ActiveState_DoesNotDuplicateInput()
    {
        var messageId = Guid.NewGuid();
        var store = new InMemoryAgentStore();
        var state = new AgentExecutionState
        {
            Goal = new AgentGoal("g", 1, messageId, "q", "q", DateTime.UtcNow, "system"),
            DoneCriteria = new(),
            Plan = new AgentPlan("p", 1, AgentPlanStatus.Active, DateTime.UtcNow, DateTime.UtcNow, Array.Empty<string>(), null)
        };
        await store.SaveAsync(messageId, 1, state, CancellationToken.None);

        var svc = new AgentLoopResumeService(store);
        var resumed = await svc.ResumeAsync(messageId, "user input", CancellationToken.None);

        Assert.NotNull(resumed);
        Assert.Equal(AgentPlanStatus.Active, resumed!.Plan.Status);
        Assert.Empty(resumed.ResumeInputs);
    }
    private sealed class InMemoryAgentStore : IAgentExecutionStateStore
    {
        private readonly Dictionary<Guid, AgentExecutionState> _states = new();

        public Task SaveAsync(Guid messageId, long chatId, AgentExecutionState state, CancellationToken ct)
        {
            _states[messageId] = state;
            return Task.CompletedTask;
        }

        public Task<AgentExecutionState?> LoadAsync(Guid messageId, CancellationToken ct)
        {
            _states.TryGetValue(messageId, out var state);
            return Task.FromResult(state);
        }

        public Task SavePlanOpsAsync(string planId, IReadOnlyList<PlanHistoryOperation> ops, CancellationToken ct) => Task.CompletedTask;
        public Task SaveDecisionAsync(Guid messageId, string planId, AgentControllerDecision decision, CancellationToken ct) => Task.CompletedTask;
        public Task SaveFinalCheckAsync(Guid messageId, AgentFinalCheckResult result, CancellationToken ct) => Task.CompletedTask;
        public Task SaveReplanAtomicallyAsync(Guid messageId, long chatId, AgentExecutionState state, IReadOnlyList<PlanHistoryOperation> ops, CancellationToken ct) => Task.CompletedTask;
    }
}

using MindIxDb.Application.Orchestration;

public interface IAgentLoopResumeService
{
    Task<AgentExecutionState?> ResumeAsync(Guid messageId, string userInput, CancellationToken ct);
}

public sealed class AgentLoopResumeService : IAgentLoopResumeService
{
    private readonly IAgentExecutionStateStore _store;

    public AgentLoopResumeService(IAgentExecutionStateStore store)
    {
        _store = store;
    }

    public async Task<AgentExecutionState?> ResumeAsync(Guid messageId, string userInput, CancellationToken ct)
    {
        var state = await _store.LoadAsync(messageId, ct);
        if (state == null) return null;
        if (state.Plan.Status != AgentPlanStatus.Paused) return state;

        if (!string.IsNullOrWhiteSpace(userInput))
            state.ResumeInputs.Add(userInput.Trim());

        state.PendingQuestion = null;
        state.Plan = state.Plan with
        {
            Status = AgentPlanStatus.Active,
            UpdatedAtUtc = DateTime.UtcNow
        };
        state.UpdatedAtUtc = DateTime.UtcNow;

        await _store.SaveAsync(messageId, state.Goal.ChatId, state, ct);
        return state;
    }
}

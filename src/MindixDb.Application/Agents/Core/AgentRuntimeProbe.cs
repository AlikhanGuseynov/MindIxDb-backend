using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentRuntimeProbe : IAgentRuntimeProbe
{
    private readonly IChatAgentAppService _chatAgentAppService;

    public AgentRuntimeProbe(IChatAgentAppService chatAgentAppService)
    {
        _chatAgentAppService = chatAgentAppService;
    }

    public async Task<AgentRuntimeProbeResult> RunAsync(
        string message,
        long chatId,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _chatAgentAppService.RunAsync(chatId, message, userId, cancellationToken);

        return new AgentRuntimeProbeResult
        {
            AgentResult = result,
            Plan = result.Plan,
            Context = result.Context,
            FinalAnswer = result.FinalAnswer,
            Response = TryBuildResponseFromMetadata(result.Context)
        };
    }

    private static AgentResponseResult? TryBuildResponseFromMetadata(AgentExecutionContext context)
    {
        if (!context.Metadata.TryGetValue("lastStepResult", out var raw) || raw is null)
            return null;

        return raw as AgentResponseResult;
    }
}

public class AgentRuntimeProbeResult
{
    public ChatAgentResult AgentResult { get; set; } = new();
    public AgentExecutionPlan Plan { get; set; } = new();
    public AgentExecutionContext Context { get; set; } = new();
    public string? FinalAnswer { get; set; }
    public AgentResponseResult? Response { get; set; }
}

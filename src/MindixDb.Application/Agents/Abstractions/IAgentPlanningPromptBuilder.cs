using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentPlanningPromptBuilder
{
    string BuildPrompt(AgentExecutionContext context);
}

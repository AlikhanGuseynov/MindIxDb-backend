using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentResponseBuilder
{
    AgentResponseResult Build(AgentExecutionContext context);
}

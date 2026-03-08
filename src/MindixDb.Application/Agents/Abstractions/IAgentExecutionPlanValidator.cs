using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentExecutionPlanValidator
{
    AgentExecutionPlanValidationResult Validate(AgentExecutionPlan? plan, AgentExecutionContext? context = null);
}

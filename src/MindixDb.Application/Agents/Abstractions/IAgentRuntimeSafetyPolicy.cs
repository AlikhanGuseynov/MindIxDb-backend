using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentRuntimeSafetyPolicy
{
    AgentRuntimeSafetyPolicyResult GetEffectivePolicy(AgentExecutionContext context);
    AgentRuntimeSafetyPolicyResult EvaluatePlan(AgentExecutionContext context, AgentExecutionPlan plan);
    AgentRuntimeSafetyPolicyResult EvaluateStep(AgentExecutionContext context, AgentExecutionStep step, IAgentTool tool);
    AgentRuntimeSafetyPolicyResult EvaluateSqlExecution(AgentExecutionContext context, string sql);
}

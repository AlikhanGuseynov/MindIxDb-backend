using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core;

public class AgentPlanner : IAgentPlanner
{
    private readonly IConfiguration _configuration;
    private readonly IAgentExecutionPlanValidator _executionPlanValidator;
    private readonly ILlmAgentPlanner _llmAgentPlanner;
    private readonly IAgentObservabilityService _observability;
    private readonly ILogger<AgentPlanner> _logger;
    private readonly RuleBasedAgentPlanner _ruleBasedAgentPlanner;

    public AgentPlanner(
        IConfiguration configuration,
        RuleBasedAgentPlanner ruleBasedAgentPlanner,
        ILlmAgentPlanner llmAgentPlanner,
        IAgentExecutionPlanValidator executionPlanValidator,
        IAgentObservabilityService observability,
        ILogger<AgentPlanner> logger)
    {
        _configuration = configuration;
        _ruleBasedAgentPlanner = ruleBasedAgentPlanner;
        _llmAgentPlanner = llmAgentPlanner;
        _executionPlanValidator = executionPlanValidator;
        _observability = observability;
        _logger = logger;
    }

    public async Task<AgentExecutionPlan> BuildPlanAsync(
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var mode = _configuration.GetValue<string>("AgentRuntime:PlannerMode") ?? "RuleBased";

        _logger.LogInformation(
            "Agent planner mode selected. RunId: {RunId}, ChatId: {ChatId}, PlannerMode: {PlannerMode}",
            context.RunId,
            context.ChatId,
            mode);

        _observability.RecordPlannerSelection(context, mode, fallbackUsed: false);

        if (string.Equals(mode, "Llm", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                context.Metadata["llm_planner_attempted"] = true;

                var llmPlan = await _llmAgentPlanner.BuildPlanAsync(context, cancellationToken);
                var llmValidation = _executionPlanValidator.Validate(llmPlan, context);

                if (!llmValidation.IsValid)
                {
                    _logger.LogWarning(
                        "LLM plan rejected by validator. RunId: {RunId}, ChatId: {ChatId}, ErrorCount: {ErrorCount}",
                        context.RunId,
                        context.ChatId,
                        llmValidation.Errors.Count);

                    context.Metadata["llmPlanValidationErrors"] = llmValidation.Errors;
                    _observability.RecordFallback(context, "LlmPlanner", "RuleBasedPlanner", "LLM plan validation failed.");
                    throw new InvalidOperationException($"LLM plan validation failed: {string.Join("; ", llmValidation.Errors)}");
                }

                context.Metadata["plannerMode"] = "Llm";
                context.Metadata["plannerStepCount"] = llmValidation.NormalizedPlan.Steps.Count;

                _logger.LogInformation(
                    "LLM planning succeeded. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, Steps: {StepCount}",
                    context.RunId,
                    context.ChatId,
                    llmValidation.NormalizedPlan.PlanId,
                    llmValidation.NormalizedPlan.Steps.Count);

                return llmValidation.NormalizedPlan;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "LLM planning failed. Falling back to RuleBased planner. RunId: {RunId}, ChatId: {ChatId}",
                    context.RunId,
                    context.ChatId);

                context.Metadata["plannerFallback"] = "RuleBased";
                context.Metadata["plannerFallbackReason"] = ex.Message;
                _observability.RecordPlannerSelection(context, "RuleBased", fallbackUsed: true, ex.Message);
            }
        }

        context.Metadata["llm_planner_attempted"] = string.Equals(mode, "Llm", StringComparison.OrdinalIgnoreCase);

        var ruleBasedPlan = await _ruleBasedAgentPlanner.BuildPlanAsync(context, cancellationToken);
        var ruleBasedValidation = _executionPlanValidator.Validate(ruleBasedPlan, context);

        if (!ruleBasedValidation.IsValid)
        {
            _logger.LogError(
                "RuleBased plan failed validation. RunId: {RunId}, ChatId: {ChatId}, ErrorCount: {ErrorCount}",
                context.RunId,
                context.ChatId,
                ruleBasedValidation.Errors.Count);

            context.Metadata["plannerMode"] = "RuleBased";
            context.Metadata["ruleBasedPlanValidationErrors"] = ruleBasedValidation.Errors;

            throw new InvalidOperationException($"RuleBased plan validation failed: {string.Join("; ", ruleBasedValidation.Errors)}");
        }

        context.Metadata["plannerMode"] = "RuleBased";
        context.Metadata["plannerStepCount"] = ruleBasedValidation.NormalizedPlan.Steps.Count;

        _logger.LogInformation(
            "RuleBased planning selected. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, Steps: {StepCount}",
            context.RunId,
            context.ChatId,
            ruleBasedValidation.NormalizedPlan.PlanId,
            ruleBasedValidation.NormalizedPlan.Steps.Count);

        return ruleBasedValidation.NormalizedPlan;
    }
}

using System.Diagnostics;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentToolExecutor : IAgentToolExecutor
{
    private readonly ILogger<AgentToolExecutor> _logger;
    private readonly IAgentObservabilityService _observability;
    private readonly IAgentRuntimeSafetyPolicy _runtimeSafetyPolicy;
    private readonly AgentToolRegistry _toolRegistry;

    public AgentToolExecutor(
        AgentToolRegistry toolRegistry,
        IAgentRuntimeSafetyPolicy runtimeSafetyPolicy,
        IAgentObservabilityService observability,
        ILogger<AgentToolExecutor> logger)
    {
        _toolRegistry = toolRegistry;
        _runtimeSafetyPolicy = runtimeSafetyPolicy;
        _observability = observability;
        _logger = logger;
    }

    public async Task<AgentToolExecutionResult> ExecuteAsync(
        AgentToolExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Context);

        var started = Stopwatch.StartNew();
        var result = new AgentToolExecutionResult
        {
            Succeeded = false,
            OutputKind = MapOutputKind(request.StepType)
        };

        AgentToolTrace? toolTrace = null;
        IAgentTool? resolvedTool = null;

        try
        {
            resolvedTool = _toolRegistry.Resolve(request.ToolName);
            var tool = resolvedTool;
            if (!tool.IsEnabled)
            {
                result.Error = $"Tool '{tool.Name}' is disabled.";
                return result;
            }

            var syntheticStep = new AgentExecutionStep
            {
                StepId = request.StepId,
                StepType = request.StepType,
                ToolName = request.ToolName,
                ArgumentsJson = request.ArgumentsJson
            };

            var safety = _runtimeSafetyPolicy.EvaluateStep(request.Context, syntheticStep, tool);
            if (!safety.IsAllowed)
            {
                request.Context.BlockedBySafetyPolicy = true;
                request.Context.SafetyErrors.AddRange(safety.Errors);
                request.Context.Metadata["safety_policy_blocked"] = true;
                _observability.RecordSafetyPolicyBlocked(request.Context, safety, "tool-executor");
                result.Error = $"Safety policy blocked tool '{tool.Name}': {string.Join("; ", safety.Errors)}";
                return result;
            }

            _observability.RecordSafetyPolicyApplied(request.Context, safety, "tool-executor");
            toolTrace = _observability.RecordToolStarted(request.Context, syntheticStep, tool);

            var payload = await ExecuteByCategoryAsync(
                tool,
                request.ArgumentsJson,
                request,
                cancellationToken);

            result.Succeeded = true;
            result.PayloadJson = AgentExecutionContext.SerializeStepOutputPayload(payload);
            result.OutputKind = MapOutputKind(request.StepType);
            _observability.RecordToolCompleted(request.Context, toolTrace, tool);

            _logger.LogInformation(
                "Agent tool executed via executor. RunId: {RunId}, StepId: {StepId}, ToolName: {ToolName}, Category: {Category}, Succeeded: {Succeeded}",
                request.RunId,
                request.StepId,
                tool.Name,
                tool.Category,
                result.Succeeded);
        }
        catch (Exception ex)
        {
            result.Succeeded = false;
            result.Error = ex.Message;

            if (toolTrace is not null && resolvedTool is not null)
                _observability.RecordToolFailed(request.Context, toolTrace, resolvedTool, ex.Message);

            _logger.LogError(
                ex,
                "Agent tool executor failed. RunId: {RunId}, StepId: {StepId}, ToolName: {ToolName}",
                request.RunId,
                request.StepId,
                request.ToolName);
        }
        finally
        {
            started.Stop();
            result.DurationMs = started.Elapsed.TotalMilliseconds;
        }

        return result;
    }

    private async Task<object?> ExecuteByCategoryAsync(
        IAgentTool tool,
        string argumentsJson,
        AgentToolExecutionRequest request,
        CancellationToken cancellationToken)
    {
        return tool.Category switch
        {
            AgentToolCategory.ProjectContext => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            AgentToolCategory.Sql => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            AgentToolCategory.Response => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            AgentToolCategory.PythonData => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            AgentToolCategory.Ml => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            AgentToolCategory.Visualization => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            AgentToolCategory.Export => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            AgentToolCategory.Automation => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken),
            _ => await ExecuteLocalAsync(tool, argumentsJson, request, cancellationToken)
        };
    }

    private static Task<object?> ExecuteLocalAsync(
        IAgentTool tool,
        string argumentsJson,
        AgentToolExecutionRequest request,
        CancellationToken cancellationToken)
    {
        return tool.ExecuteAsync(argumentsJson, request.Context, cancellationToken);
    }

    private static string MapOutputKind(AgentStepType stepType)
    {
        return stepType switch
        {
            AgentStepType.DetectIntent => AgentOutputKind.Intent,
            AgentStepType.FindSchemaContext => AgentOutputKind.SchemaContext,
            AgentStepType.GenerateSql => AgentOutputKind.GeneratedSql,
            AgentStepType.ValidateSql => AgentOutputKind.ValidatedSql,
            AgentStepType.ExecuteSql => AgentOutputKind.QueryResult,
            AgentStepType.SummarizeResult => AgentOutputKind.FinalResponse,
            _ => AgentOutputKind.Other
        };
    }
}

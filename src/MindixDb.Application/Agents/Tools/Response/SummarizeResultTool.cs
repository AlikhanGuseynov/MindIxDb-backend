using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Tools.Response;

public class SummarizeResultTool : IAgentTool
{
    private readonly IAgentResponseBuilder _responseBuilder;
    private readonly ILogger<SummarizeResultTool> _logger;

    public SummarizeResultTool(IAgentResponseBuilder responseBuilder, ILogger<SummarizeResultTool> logger)
    {
        _responseBuilder = responseBuilder;
        _logger = logger;
    }

    public string Name => "summarize_result";
    public string Description => "Builds a deterministic final answer from execution context and query results.";

    public AgentToolCategory Category => AgentToolCategory.Response;
    public IReadOnlyCollection<string> Tags => ["response", "summary", "final-answer"];
    public IReadOnlyCollection<AgentStepType> AllowedStepTypes => [AgentStepType.SummarizeResult];
    public string? InputDescription => "Execution context with query result and metadata.";
    public string? OutputDescription => "Deterministic final answer and response summary payload.";


    public Task<object?> ExecuteAsync(
        string arguments,
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "SummarizeResultTool started. RunId: {RunId}, ChatId: {ChatId}, HasResult: {HasResult}, RowCount: {RowCount}",
            context.RunId,
            context.ChatId,
            !string.IsNullOrWhiteSpace(context.QueryResult),
            context.ResultRowCount);

        var response = _responseBuilder.Build(context);

        context.FinalAnswer = response.FinalAnswer;
        context.Metadata["response_mode"] = response.ResponseMode;
        context.Metadata["response_included_sql"] = response.IncludedSql;
        context.Metadata["response_row_count"] = context.ResultRowCount;
        context.Metadata["response_table_count"] = response.IncludedTables.Count;

        if (response.ResultPreview is not null)
            context.Metadata["response_preview"] = response.ResultPreview;

        _logger.LogInformation(
            "SummarizeResultTool completed. RunId: {RunId}, ResponseMode: {ResponseMode}, FinalAnswerLength: {Length}",
            context.RunId,
            response.ResponseMode,
            response.FinalAnswer.Length);

        return Task.FromResult<object?>(response);
    }
}

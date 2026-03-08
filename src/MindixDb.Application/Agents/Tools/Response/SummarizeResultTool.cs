using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Tools.Response;

public class SummarizeResultTool : IAgentTool
{
    private readonly IAgentResponseBuilder _responseBuilder;
    private readonly IAgentAnswerGenerator _answerGenerator;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SummarizeResultTool> _logger;

    public SummarizeResultTool(
        IAgentResponseBuilder responseBuilder,
        IAgentAnswerGenerator answerGenerator,
        IConfiguration configuration,
        ILogger<SummarizeResultTool> logger)
    {
        _responseBuilder = responseBuilder;
        _answerGenerator = answerGenerator;
        _configuration = configuration;
        _logger = logger;
    }

    public string Name => "summarize_result";
    public string Description => "Builds a final answer from execution context and query results with LLM-first fallback to deterministic mode.";

    public AgentToolCategory Category => AgentToolCategory.Response;
    public IReadOnlyCollection<string> Tags => ["response", "summary", "final-answer"];
    public IReadOnlyCollection<AgentStepType> AllowedStepTypes => [AgentStepType.SummarizeResult];
    public string? InputDescription => "Execution context with query result and metadata.";
    public string? OutputDescription => "Final answer and response summary payload.";


    public async Task<object?> ExecuteAsync(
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
        var useLlmAnswerGeneration = _configuration.GetValue<bool?>("AgentRuntime:UseLlmAnswerGeneration") ?? true;

        context.Metadata["llm_answer_generation_enabled"] = useLlmAnswerGeneration;

        if (useLlmAnswerGeneration)
        {
            try
            {
                var llmAnswer = await _answerGenerator.GenerateAnswerAsync(context, cancellationToken);
                response.FinalAnswer = llmAnswer;
                response.ResponseMode = "llm-context-success";
                context.Metadata["llm_answer_generation_used"] = true;
            }
            catch (Exception ex)
            {
                context.Metadata["llm_answer_generation_used"] = true;
                context.Metadata["llm_answer_generation_fallback_reason"] = ex.Message;
                response.ResponseMode = "deterministic-context-fallback";

                _logger.LogWarning(
                    ex,
                    "SummarizeResultTool falling back to deterministic response. RunId: {RunId}, ChatId: {ChatId}",
                    context.RunId,
                    context.ChatId);
            }
        }
        else
        {
            context.Metadata["llm_answer_generation_used"] = false;
            context.Metadata["llm_answer_generation_fallback_reason"] = "disabled_by_configuration";
        }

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

        return response;
    }
}

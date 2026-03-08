using System.Diagnostics;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core;

public class LlmAgentAnswerGenerator : IAgentAnswerGenerator
{
    private readonly IAiProviderFactory _aiProviderFactory;
    private readonly AgentAnswerPromptBuilder _promptBuilder;
    private readonly IAgentObservabilityService _observability;
    private readonly ILogger<LlmAgentAnswerGenerator> _logger;

    public LlmAgentAnswerGenerator(
        IAiProviderFactory aiProviderFactory,
        AgentAnswerPromptBuilder promptBuilder,
        IAgentObservabilityService observability,
        ILogger<LlmAgentAnswerGenerator> logger)
    {
        _aiProviderFactory = aiProviderFactory;
        _promptBuilder = promptBuilder;
        _observability = observability;
        _logger = logger;
    }

    public async Task<string> GenerateAnswerAsync(
        AgentExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var promptData = _promptBuilder.Build(context);
        var timer = Stopwatch.StartNew();

        _observability.RecordLlmAnswerGenerationStarted(context, promptData.PromptTokenEstimate);

        try
        {
            var provider = _aiProviderFactory.GetProvider(AiModel.Gpt41Mini);
            var answer = await provider.GenerateAnswerAsync(promptData.Prompt, cancellationToken);
            timer.Stop();

            var normalized = answer?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(normalized))
                throw new InvalidOperationException("LLM answer generation returned empty content.");

            _observability.RecordLlmAnswerGenerationSuccess(
                context,
                promptData.PromptTokenEstimate,
                timer.Elapsed.TotalMilliseconds,
                fallbackUsed: false);

            _logger.LogInformation(
                "LLM answer generation completed. RunId: {RunId}, ChatId: {ChatId}, AnswerLength: {AnswerLength}, DurationMs: {DurationMs}",
                context.RunId,
                context.ChatId,
                normalized.Length,
                timer.Elapsed.TotalMilliseconds);

            return normalized;
        }
        catch (Exception ex)
        {
            timer.Stop();

            _observability.RecordLlmAnswerGenerationFailed(
                context,
                promptData.PromptTokenEstimate,
                timer.Elapsed.TotalMilliseconds,
                fallbackUsed: true,
                ex.Message);

            _logger.LogWarning(
                ex,
                "LLM answer generation failed. RunId: {RunId}, ChatId: {ChatId}, DurationMs: {DurationMs}",
                context.RunId,
                context.ChatId,
                timer.Elapsed.TotalMilliseconds);

            throw;
        }
    }
}

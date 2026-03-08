using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class ChatAgentAppService : IChatAgentAppService
{
    private readonly IChatAgent _chatAgent;
    private readonly ILogger<ChatAgentAppService> _logger;

    public ChatAgentAppService(IChatAgent chatAgent, ILogger<ChatAgentAppService> logger)
    {
        _chatAgent = chatAgent;
        _logger = logger;
    }

    public async Task<ChatAgentResult> RunAsync(
        long chatId,
        string userMessage,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "ChatAgentAppService run started. ChatId: {ChatId}, HasUserId: {HasUserId}",
            chatId,
            userId.HasValue);

        try
        {
            var result = await _chatAgent.RunAsync(chatId, userMessage, userId, cancellationToken);

            _logger.LogInformation(
                "ChatAgentAppService run completed. ChatId: {ChatId}, Status: {Status}, FinalAnswerLength: {FinalAnswerLength}",
                chatId,
                result.Status,
                result.FinalAnswer?.Length ?? 0);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ChatAgentAppService run failed. ChatId: {ChatId}", chatId);
            throw;
        }
    }
}

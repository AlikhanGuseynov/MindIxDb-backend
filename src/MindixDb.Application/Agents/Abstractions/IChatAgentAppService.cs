using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IChatAgentAppService
{
    Task<ChatAgentResult> RunAsync(
        long chatId,
        string userMessage,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
}

using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentSqlExecutionService
{
    Task<AgentSqlExecutionResult> ExecuteAsync(
        long chatId,
        long databaseId,
        string sql,
        int? maxResultRows = null,
        int? timeoutSeconds = null,
        CancellationToken cancellationToken = default);
}

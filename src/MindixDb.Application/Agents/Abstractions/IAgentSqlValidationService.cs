using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentSqlValidationService
{
    AgentSqlValidationResult Validate(string? sql, int defaultLimit = 200);
}

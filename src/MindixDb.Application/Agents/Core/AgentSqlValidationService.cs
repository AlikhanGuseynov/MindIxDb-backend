using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core.Models;
using MindIxDb.Shared.Utils;

namespace MindixDb.Application.Agents.Core;

public class AgentSqlValidationService : IAgentSqlValidationService
{
    private readonly ILogger<AgentSqlValidationService> _logger;

    public AgentSqlValidationService(ILogger<AgentSqlValidationService> logger)
    {
        _logger = logger;
    }

    public AgentSqlValidationResult Validate(string? sql, int defaultLimit = 200)
    {
        _logger.LogInformation("Agent SQL validation started. DefaultLimit: {DefaultLimit}", defaultLimit);

        var result = new AgentSqlValidationResult();

        try
        {
            var normalized = SqlGuard.EnsureSelectWithLimit(sql ?? string.Empty, defaultLimit);
            result.IsValid = true;
            result.NormalizedSql = normalized;

            _logger.LogInformation("Agent SQL validation passed. NormalizedSql: {Sql}", normalized);
        }
        catch (Exception ex)
        {
            result.IsValid = false;
            result.Errors.Add(ex.Message);
            _logger.LogWarning(ex, "Agent SQL validation failed.");
        }

        return result;
    }
}

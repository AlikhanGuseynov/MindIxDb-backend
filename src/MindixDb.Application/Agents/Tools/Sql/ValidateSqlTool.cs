using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Tools.Sql;

public class ValidateSqlTool : IAgentTool
{
    private readonly IAgentSqlValidationService _validationService;
    private readonly ILogger<ValidateSqlTool> _logger;

    public ValidateSqlTool(IAgentSqlValidationService validationService, ILogger<ValidateSqlTool> logger)
    {
        _validationService = validationService;
        _logger = logger;
    }

    public string Name => "validate_sql";
    public string Description => "Validates generated SQL using read-only guard rules for the agent runtime.";

    public AgentToolCategory Category => AgentToolCategory.Sql;
    public IReadOnlyCollection<string> Tags => ["sql", "validation", "read-only"];
    public IReadOnlyCollection<AgentStepType> AllowedStepTypes => [AgentStepType.ValidateSql];
    public string? InputDescription => "Generated SQL statement.";
    public string? OutputDescription => "Validation status and normalized SQL.";


    public Task<object?> ExecuteAsync(
        string arguments,
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "ValidateSqlTool started. RunId: {RunId}, ChatId: {ChatId}, DatabaseId: {DatabaseId}",
            context.RunId,
            context.ChatId,
            context.DatabaseId);

        context.Metadata["sql_validation_run_id"] = context.RunId;

        var validation = _validationService.Validate(context.GeneratedSql, defaultLimit: 200);

        if (!validation.IsValid)
        {
            var error = validation.Errors.FirstOrDefault() ?? "SQL validation failed.";
            context.Metadata["sql_validation"] = "failed";
            context.Metadata["sql_validation_mode"] = validation.ValidationMode;
            context.Metadata["sql_validation_errors"] = validation.Errors;

            _logger.LogWarning("ValidateSqlTool failed. RunId: {RunId}, Error: {Error}", context.RunId, error);
            throw new InvalidOperationException(error);
        }

        context.ValidatedSql = validation.NormalizedSql;
        context.Metadata["sql_validation"] = "passed";
        context.Metadata["sql_validation_mode"] = validation.ValidationMode;
        context.Metadata["validated_sql"] = validation.NormalizedSql;

        _logger.LogInformation("ValidateSqlTool completed. RunId: {RunId}, ValidatedSql: {Sql}", context.RunId, validation.NormalizedSql);

        return Task.FromResult<object?>(new
        {
            isValid = validation.IsValid,
            normalizedSql = validation.NormalizedSql,
            validationMode = validation.ValidationMode,
            errors = validation.Errors
        });
    }
}

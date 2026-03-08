using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Tools.Sql;

public class ExecuteSqlTool : IAgentTool
{
    private readonly IAgentSqlExecutionService _executionService;
    private readonly IAgentRuntimeSafetyPolicy _runtimeSafetyPolicy;
    private readonly IAgentSqlValidationService _sqlValidationService;
    private readonly IAgentObservabilityService _observability;
    private readonly ILogger<ExecuteSqlTool> _logger;

    public ExecuteSqlTool(
        IAgentSqlExecutionService executionService,
        IAgentSqlValidationService sqlValidationService,
        IAgentRuntimeSafetyPolicy runtimeSafetyPolicy,
        IAgentObservabilityService observability,
        ILogger<ExecuteSqlTool> logger)
    {
        _executionService = executionService;
        _sqlValidationService = sqlValidationService;
        _runtimeSafetyPolicy = runtimeSafetyPolicy;
        _observability = observability;
        _logger = logger;
    }

    public string Name => "execute_sql";
    public string Description => "Executes validated SQL against the target database through shared SQL infrastructure.";

    public AgentToolCategory Category => AgentToolCategory.Sql;
    public IReadOnlyCollection<string> Tags => ["sql", "database", "read-only", "execution"];
    public IReadOnlyCollection<AgentStepType> AllowedStepTypes => [AgentStepType.ExecuteSql];
    public string? InputDescription => "Validated SQL and database context.";
    public string? OutputDescription => "Execution result metadata and row/column counts.";


    public async Task<object?> ExecuteAsync(
        string arguments,
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "ExecuteSqlTool started. RunId: {RunId}, ChatId: {ChatId}, DatabaseId: {DatabaseId}",
            context.RunId,
            context.ChatId,
            context.DatabaseId);

        context.Metadata["sql_execution_run_id"] = context.RunId;

        var sql = context.ValidatedSql ?? context.GeneratedSql;
        var safety = _runtimeSafetyPolicy.EvaluateSqlExecution(context, sql ?? string.Empty);
        context.SafetyPolicyApplied = true;
        context.EffectiveRowLimit = safety.EffectiveRowLimit;
        context.EffectiveTimeoutSeconds = safety.EffectiveTimeoutSeconds;
        context.Metadata["safety_max_result_rows"] = safety.EffectiveRowLimit;
        context.Metadata["safety_timeout_seconds"] = safety.EffectiveTimeoutSeconds;

        if (!safety.IsAllowed)
        {
            context.BlockedBySafetyPolicy = true;
            context.SafetyErrors.AddRange(safety.Errors);
            context.Metadata["safety_policy_blocked"] = true;
            _observability.RecordSafetyPolicyBlocked(context, safety, "sql");
            throw new InvalidOperationException($"Safety policy blocked SQL execution: {string.Join("; ", safety.Errors)}");
        }

        _observability.RecordSafetyPolicyApplied(context, safety, "sql");

        if (string.IsNullOrWhiteSpace(sql))
            throw new InvalidOperationException("No SQL is available to execute. ValidateSql step must run first.");

        var normalizedSql = _sqlValidationService.Validate(sql, safety.EffectiveRowLimit);
        if (!normalizedSql.IsValid)
            throw new InvalidOperationException(normalizedSql.Errors.FirstOrDefault() ?? "SQL validation failed before execution.");

        var execution = await _executionService.ExecuteAsync(
            context.ChatId,
            context.DatabaseId,
            normalizedSql.NormalizedSql,
            maxResultRows: safety.EffectiveRowLimit,
            timeoutSeconds: safety.EffectiveTimeoutSeconds,
            cancellationToken: cancellationToken);

        if (execution.Errors.Count > 0)
        {
            var error = execution.Errors.First();
            _logger.LogWarning("ExecuteSqlTool failed. RunId: {RunId}, Error: {Error}", context.RunId, error);
            throw new InvalidOperationException(error);
        }

        context.QueryResult = System.Text.Json.JsonSerializer.Serialize(new
        {
            columns = execution.Columns,
            rows = execution.Rows,
            rowCount = execution.RowCount,
            truncated = execution.Truncated
        });

        context.ResultColumns = execution.Columns;
        context.ResultRowCount = execution.RowCount;
        context.ResultTruncated = execution.Truncated;

        context.Metadata["execution_mode"] = execution.ExecutionMode;
        context.Metadata["executed_sql"] = execution.ExecutedSql;
        context.Metadata["result_row_count"] = execution.RowCount;
        context.Metadata["result_column_count"] = execution.Columns.Count;
        context.Metadata["sql_effective_row_limit"] = safety.EffectiveRowLimit;
        context.Metadata["sql_effective_timeout_seconds"] = safety.EffectiveTimeoutSeconds;

        _logger.LogInformation(
            "ExecuteSqlTool completed. RunId: {RunId}, RowCount: {RowCount}, ColumnCount: {ColumnCount}, EffectiveRowLimit: {EffectiveRowLimit}, TimeoutSeconds: {TimeoutSeconds}",
            context.RunId,
            execution.RowCount,
            execution.Columns.Count,
            safety.EffectiveRowLimit,
            safety.EffectiveTimeoutSeconds);

        return new
        {
            executedSql = execution.ExecutedSql,
            columns = execution.Columns,
            rowCount = execution.RowCount,
            truncated = execution.Truncated,
            executionMode = execution.ExecutionMode,
            effectiveRowLimit = safety.EffectiveRowLimit,
            effectiveTimeoutSeconds = safety.EffectiveTimeoutSeconds
        };
    }
}

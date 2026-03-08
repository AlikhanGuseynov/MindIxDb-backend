using System.Text.Json;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentSqlExecutionService : IAgentSqlExecutionService
{
    private readonly ILogger<AgentSqlExecutionService> _logger;
    private readonly ISqlExecutor _sqlExecutor;

    public AgentSqlExecutionService(ISqlExecutor sqlExecutor, ILogger<AgentSqlExecutionService> logger)
    {
        _sqlExecutor = sqlExecutor;
        _logger = logger;
    }

    public async Task<AgentSqlExecutionResult> ExecuteAsync(
        long chatId,
        long databaseId,
        string sql,
        int? maxResultRows = null,
        int? timeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Agent SQL execution started. ChatId: {ChatId}, DatabaseId: {DatabaseId}, MaxResultRows: {MaxResultRows}, TimeoutSeconds: {TimeoutSeconds}",
            chatId,
            databaseId,
            maxResultRows,
            timeoutSeconds);

        var result = new AgentSqlExecutionResult
        {
            ExecutedSql = sql,
            ExecutionMode = "database",
            EffectiveRowLimit = maxResultRows,
            EffectiveTimeoutSeconds = timeoutSeconds
        };

        if (timeoutSeconds.HasValue)
        {
            _logger.LogInformation(
                "Agent SQL timeout policy recorded. ChatId: {ChatId}, DatabaseId: {DatabaseId}, TimeoutSeconds: {TimeoutSeconds}",
                chatId,
                databaseId,
                timeoutSeconds.Value);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var payload = await _sqlExecutor.ExecuteAsync(databaseId, sql);

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            if (root.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.String)
            {
                var detail = root.TryGetProperty("detail", out var detailEl) && detailEl.ValueKind == JsonValueKind.String
                    ? detailEl.GetString()
                    : null;
                var msg = detail is null ? errorEl.GetString()! : $"{errorEl.GetString()}: {detail}";
                throw new InvalidOperationException(msg);
            }

            if (root.TryGetProperty("columns", out var columnsEl) && columnsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var col in columnsEl.EnumerateArray())
                {
                    if (col.ValueKind == JsonValueKind.String)
                    {
                        result.Columns.Add(col.GetString() ?? string.Empty);
                    }
                    else if (col.ValueKind == JsonValueKind.Object && col.TryGetProperty("name", out var nameEl))
                    {
                        result.Columns.Add(nameEl.GetString() ?? string.Empty);
                    }
                }
            }

            if (root.TryGetProperty("rows", out var rowsEl) && rowsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in rowsEl.EnumerateArray())
                {
                    var values = JsonSerializer.Deserialize<object?[]>(row.GetRawText()) ?? Array.Empty<object?>();
                    result.Rows.Add(values);
                }
            }

            result.RowCount = root.TryGetProperty("rowCount", out var rcEl) && rcEl.ValueKind == JsonValueKind.Number
                ? rcEl.GetInt32()
                : result.Rows.Count;

            result.Truncated = root.TryGetProperty("truncated", out var trEl) && trEl.ValueKind == JsonValueKind.True;

            if (maxResultRows is > 0 && result.Rows.Count > maxResultRows.Value)
            {
                result.Rows = result.Rows.Take(maxResultRows.Value).ToList();
                result.RowCount = result.Rows.Count;
                result.Truncated = true;

                _logger.LogInformation(
                    "Agent SQL execution rows capped by safety policy. ChatId: {ChatId}, DatabaseId: {DatabaseId}, AppliedMaxRows: {AppliedMaxRows}",
                    chatId,
                    databaseId,
                    maxResultRows.Value);
            }

            _logger.LogInformation(
                "Agent SQL execution completed. ChatId: {ChatId}, DatabaseId: {DatabaseId}, RowCount: {RowCount}, ColumnCount: {ColumnCount}",
                chatId,
                databaseId,
                result.RowCount,
                result.Columns.Count);
        }
        catch (Exception ex)
        {
            result.Errors.Add(ex.Message);
            _logger.LogError(
                ex,
                "Agent SQL execution failed. ChatId: {ChatId}, DatabaseId: {DatabaseId}",
                chatId,
                databaseId);
        }

        return result;
    }
}

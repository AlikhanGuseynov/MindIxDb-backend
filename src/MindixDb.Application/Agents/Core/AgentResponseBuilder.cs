using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentResponseBuilder : IAgentResponseBuilder
{
    private readonly ILogger<AgentResponseBuilder> _logger;

    public AgentResponseBuilder(ILogger<AgentResponseBuilder> logger)
    {
        _logger = logger;
    }

    public AgentResponseResult Build(AgentExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _logger.LogInformation(
            "Agent response building started. RunId: {RunId}, ChatId: {ChatId}, HasResult: {HasResult}, RowCount: {RowCount}, Truncated: {Truncated}",
            context.RunId,
            context.ChatId,
            !string.IsNullOrWhiteSpace(context.QueryResult),
            context.ResultRowCount,
            context.ResultTruncated);

        var response = new AgentResponseResult
        {
            IncludedSql = context.ValidatedSql ?? context.GeneratedSql,
            IncludedTables = context.GeneratedTables.Count > 0 ? context.GeneratedTables : context.RelevantTables,
            IncludedColumns = context.ResultColumns.Count > 0 ? context.ResultColumns : context.GeneratedColumns,
            Errors = context.Errors.ToList()
        };

        response.ResultPreview = TryBuildPreview(context.QueryResult);

        if (context.Errors.Count > 0)
        {
            response.ResponseMode = "deterministic-context-error";
            response.SummaryText = $"Request processing failed with {context.Errors.Count} error(s).";
            response.FinalAnswer = BuildErrorAnswer(response, context);

            _logger.LogWarning(
                "Agent response built in error mode. RunId: {RunId}, ChatId: {ChatId}, ErrorCount: {ErrorCount}",
                context.RunId,
                context.ChatId,
                context.Errors.Count);

            return response;
        }

        response.ResponseMode = "deterministic-context-success";
        response.SummaryText = "Request processed successfully.";
        response.FinalAnswer = BuildSuccessAnswer(response, context);

        _logger.LogInformation(
            "Agent response built in success mode. RunId: {RunId}, ChatId: {ChatId}, RowCount: {RowCount}, ResponseMode: {ResponseMode}",
            context.RunId,
            context.ChatId,
            context.ResultRowCount,
            response.ResponseMode);

        return response;
    }

    private static string BuildSuccessAnswer(AgentResponseResult response, AgentExecutionContext context)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Request processed successfully.");

        if (response.IncludedTables.Count > 0)
            sb.AppendLine($"Relevant tables: {string.Join(", ", response.IncludedTables)}.");

        sb.AppendLine($"Rows returned: {context.ResultRowCount?.ToString() ?? "unknown"}.");
        sb.AppendLine($"Result truncated: {(context.ResultTruncated == true ? "yes" : "no")}.");

        if (!string.IsNullOrWhiteSpace(response.IncludedSql))
            sb.AppendLine($"Executed SQL: {response.IncludedSql}");

        return sb.ToString().TrimEnd();
    }

    private static string BuildErrorAnswer(AgentResponseResult response, AgentExecutionContext context)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Request processing failed.");
        sb.AppendLine($"Errors: {string.Join("; ", response.Errors)}.");

        if (!string.IsNullOrWhiteSpace(response.IncludedSql))
            sb.AppendLine($"Last SQL: {response.IncludedSql}");

        if (context.GeneratedTables.Count > 0)
            sb.AppendLine($"Generated tables: {string.Join(", ", context.GeneratedTables)}.");

        return sb.ToString().TrimEnd();
    }

    private static object? TryBuildPreview(string? queryResult)
    {
        if (string.IsNullOrWhiteSpace(queryResult))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(queryResult);
            var root = doc.RootElement;

            var columns = root.TryGetProperty("columns", out var columnsEl)
                ? columnsEl.EnumerateArray()
                    .Take(5)
                    .Select(col => col.ValueKind == JsonValueKind.String
                        ? col.GetString() ?? string.Empty
                        : col.TryGetProperty("name", out var nameEl)
                            ? nameEl.GetString() ?? string.Empty
                            : string.Empty)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .ToList()
                : new List<string>();

            var rows = root.TryGetProperty("rows", out var rowsEl) && rowsEl.ValueKind == JsonValueKind.Array
                ? rowsEl.EnumerateArray().Take(3).Select(row => row.GetRawText()).ToList()
                : new List<string>();

            return new { columns, rows };
        }
        catch
        {
            return queryResult.Length <= 500 ? queryResult : queryResult[..500] + "...";
        }
    }
}

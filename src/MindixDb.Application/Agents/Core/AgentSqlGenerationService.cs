using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentSqlGenerationService : IAgentSqlGenerationService
{
    private readonly ILogger<AgentSqlGenerationService> _logger;

    public AgentSqlGenerationService(ILogger<AgentSqlGenerationService> logger)
    {
        _logger = logger;
    }

    public AgentSqlGenerationResult Generate(AgentExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _logger.LogInformation(
            "Agent SQL generation started. RunId: {RunId}, ChatId: {ChatId}, RelevantTables: {RelevantTableCount}, AvailableTables: {AvailableTableCount}, DatabaseType: {DatabaseType}",
            context.RunId,
            context.ChatId,
            context.RelevantTables.Count,
            context.AvailableTables.Count,
            context.DatabaseType);

        var result = new AgentSqlGenerationResult();
        var selectedTable = SelectTable(context);

        if (string.IsNullOrWhiteSpace(selectedTable))
        {
            result.Sql = "select 1;";
            result.ReasoningSummary = "No relevant or available table found; using conservative fallback query.";

            _logger.LogInformation("Agent SQL generation fallback used. RunId: {RunId}, SQL: {Sql}", context.RunId, result.Sql);
            return result;
        }

        var selectedColumns = context.AvailableColumns
            .Where(column => string.Equals(column.TableName, selectedTable, StringComparison.OrdinalIgnoreCase))
            .Select(column => column.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name)
            .ToList();

        result.UsedTables.Add(selectedTable);
        result.UsedColumns.AddRange(selectedColumns);

        result.Sql = $"select * from {selectedTable} limit 10;";
        result.ReasoningSummary =
            $"Selected table '{selectedTable}' using schema-aware rules and generated read-only query with limit.";

        _logger.LogInformation(
            "Agent SQL generation completed. RunId: {RunId}, SelectedTable: {SelectedTable}, ColumnCount: {ColumnCount}, SQL: {Sql}",
            context.RunId,
            selectedTable,
            selectedColumns.Count,
            result.Sql);

        return result;
    }

    private static string? SelectTable(AgentExecutionContext context)
    {
        var prioritizedRelevant = context.RelevantTables
            .OrderByDescending(name => name.Contains("customers", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(name => name.Contains("orders", StringComparison.OrdinalIgnoreCase))
            .ThenBy(name => name)
            .FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(prioritizedRelevant))
            return prioritizedRelevant;

        var fallbackAvailable = context.AvailableTables
            .Select(table => table.Name)
            .OrderByDescending(name => name.Contains("customers", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(name => name.Contains("orders", StringComparison.OrdinalIgnoreCase))
            .ThenBy(name => name)
            .FirstOrDefault();

        return fallbackAvailable;
    }
}

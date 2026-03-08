using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Tools.ProjectContext;

public class FindSchemaContextTool : IAgentTool
{
    private readonly IAgentProjectContextService _projectContextService;
    private readonly ILogger<FindSchemaContextTool> _logger;

    public FindSchemaContextTool(
        IAgentProjectContextService projectContextService,
        ILogger<FindSchemaContextTool> logger)
    {
        _projectContextService = projectContextService;
        _logger = logger;
    }

    public string Name => "find_schema_context";
    public string Description => "Loads project/database schema context and selects relevant tables/columns for the message.";

    public AgentToolCategory Category => AgentToolCategory.ProjectContext;
    public IReadOnlyCollection<string> Tags => ["schema", "context", "tables", "columns"];
    public IReadOnlyCollection<AgentStepType> AllowedStepTypes => [AgentStepType.FindSchemaContext];
    public string? InputDescription => "ChatId and user message context.";
    public string? OutputDescription => "Loaded schema and relevant tables/columns.";


    public async Task<object?> ExecuteAsync(
        string arguments,
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("FindSchemaContextTool started. ChatId: {ChatId}", context.ChatId);

        var loaded = await _projectContextService.LoadAsync(context.ChatId, cancellationToken);

        if (loaded.Errors.Count > 0)
        {
            foreach (var error in loaded.Errors)
            {
                context.Errors.Add(error);
            }

            _logger.LogWarning(
                "FindSchemaContextTool context load had {ErrorCount} error(s). ChatId: {ChatId}",
                loaded.Errors.Count,
                context.ChatId);
        }

        context.ProjectId = loaded.ProjectId ?? context.ProjectId;
        context.DatabaseId = loaded.DatabaseId ?? context.DatabaseId;
        context.ChatName = loaded.ChatName;
        context.DatabaseType = loaded.DatabaseType;
        context.AvailableTables = loaded.AvailableTables;
        context.AvailableColumns = loaded.AvailableColumns;

        var message = context.UserMessage?.ToLowerInvariant() ?? string.Empty;
        var tableMatches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (message.Contains("orders", StringComparison.Ordinal))
        {
            foreach (var table in context.AvailableTables
                         .Where(table => table.Name.Contains("orders", StringComparison.OrdinalIgnoreCase)
                                         || (table.DisplayName?.Contains("orders", StringComparison.OrdinalIgnoreCase)
                                             ?? false)))
            {
                tableMatches.Add(table.Name);
            }
        }

        if (message.Contains("customers", StringComparison.Ordinal))
        {
            foreach (var table in context.AvailableTables
                         .Where(table => table.Name.Contains("customers", StringComparison.OrdinalIgnoreCase)
                                         || (table.DisplayName?.Contains("customers", StringComparison.OrdinalIgnoreCase)
                                             ?? false)))
            {
                tableMatches.Add(table.Name);
            }
        }

        context.RelevantTables = tableMatches.OrderBy(name => name).ToList();

        context.RelevantColumns = context.AvailableColumns
            .Where(column => context.RelevantTables.Contains(column.TableName, StringComparer.OrdinalIgnoreCase))
            .Select(column => $"{column.TableName}.{column.Name}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name)
            .ToList();

        context.Metadata["schema_resolution_mode"] = "database-backed";
        context.Metadata["available_table_count"] = context.AvailableTables.Count;
        context.Metadata["available_column_count"] = context.AvailableColumns.Count;
        context.Metadata["relevant_table_count"] = context.RelevantTables.Count;

        _logger.LogInformation(
            "FindSchemaContextTool completed. ChatId: {ChatId}, ProjectId: {ProjectId}, DatabaseId: {DatabaseId}, Tables: {TableCount}, Columns: {ColumnCount}, RelevantTables: {RelevantTableCount}",
            context.ChatId,
            context.ProjectId,
            context.DatabaseId,
            context.AvailableTables.Count,
            context.AvailableColumns.Count,
            context.RelevantTables.Count);

        return new
        {
            context.ProjectId,
            context.DatabaseId,
            context.ChatName,
            context.DatabaseType,
            availableTables = context.AvailableTables.Select(table => table.Name).ToArray(),
            availableColumns = context.AvailableColumns.Select(column => $"{column.TableName}.{column.Name}").ToArray(),
            relevantTables = context.RelevantTables,
            relevantColumns = context.RelevantColumns
        };
    }
}

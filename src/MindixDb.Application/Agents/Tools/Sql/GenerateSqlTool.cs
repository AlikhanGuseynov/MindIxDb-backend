using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Tools.Sql;

public class GenerateSqlTool : IAgentTool
{
    private readonly IAgentSqlGenerationService _sqlGenerationService;
    private readonly ILogger<GenerateSqlTool> _logger;

    public GenerateSqlTool(
        IAgentSqlGenerationService sqlGenerationService,
        ILogger<GenerateSqlTool> logger)
    {
        _sqlGenerationService = sqlGenerationService;
        _logger = logger;
    }

    public string Name => "generate_sql";
    public string Description => "Generates deterministic schema-aware SQL for the request.";

    public AgentToolCategory Category => AgentToolCategory.Sql;
    public IReadOnlyCollection<string> Tags => ["sql", "generation", "query"];
    public IReadOnlyCollection<AgentStepType> AllowedStepTypes => [AgentStepType.GenerateSql];
    public string? InputDescription => "Intent and schema context from previous steps.";
    public string? OutputDescription => "Generated SQL with used tables/columns metadata.";


    public Task<object?> ExecuteAsync(
        string arguments,
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "GenerateSqlTool started. RunId: {RunId}, ChatId: {ChatId}, RelevantTables: {RelevantTableCount}, AvailableTables: {AvailableTableCount}",
            context.RunId,
            context.ChatId,
            context.RelevantTables.Count,
            context.AvailableTables.Count);

        context.Metadata["sql_generation_run_id"] = context.RunId;

        var generation = _sqlGenerationService.Generate(context);

        context.GeneratedSql = generation.Sql;
        context.GeneratedTables = generation.UsedTables;
        context.GeneratedColumns = generation.UsedColumns;
        context.SqlGenerationReasoningSummary = generation.ReasoningSummary;

        foreach (var error in generation.Errors)
        {
            context.Errors.Add(error);
        }

        context.Metadata["generated_sql_source"] = "schema-aware";
        context.Metadata["generated_sql_tables"] = generation.UsedTables;
        context.Metadata["generated_sql_columns"] = generation.UsedColumns;
        context.Metadata["sql_generation_mode"] = generation.GenerationMode;

        _logger.LogInformation(
            "GenerateSqlTool completed. RunId: {RunId}, SQL: {Sql}, UsedTables: {UsedTableCount}, UsedColumns: {UsedColumnCount}",
            context.RunId,
            generation.Sql,
            generation.UsedTables.Count,
            generation.UsedColumns.Count);

        return Task.FromResult<object?>(new
        {
            sql = generation.Sql,
            usedTables = generation.UsedTables,
            usedColumns = generation.UsedColumns,
            generationMode = generation.GenerationMode,
            reasoningSummary = generation.ReasoningSummary,
            errors = generation.Errors
        });
    }
}

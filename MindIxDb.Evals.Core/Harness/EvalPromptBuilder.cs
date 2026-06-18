using MindIxDb.Application.Orchestration;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Декоратор над реальным PromptBuilder. Перехватывает ровно две вещи:
///  - BuildSchemaDescription -> отдаёт схему сценария напрямую (без цепочки schema-revisions/access-guard);
///  - BuildIntro -> отдаёт intro из PromptVariant (рычаг оптимизации промпта).
/// Всё остальное делегируется настоящему PromptBuilder без изменений.
/// </summary>
public sealed class EvalPromptBuilder : IPromptBuilder
{
    private readonly PromptBuilder _inner;
    private readonly EvalRunContext _run;

    public EvalPromptBuilder(PromptBuilder inner, EvalRunContext run)
    {
        _inner = inner;
        _run = run;
    }

    public string BuildIntro()
        => _run.Variant.IntroOverride ?? _inner.BuildIntro();

    public Task<string> BuildSchemaDescription(long projectId, long databaseId, Guid userId)
        => Task.FromResult(_inner.BuildSchemaDescriptionFromTable(ToPromptSchema(_run.Scenario.Schema)));

    public string BuildSchemaDescriptionFromTable(List<TableSchemaForPromptDto> schema)
        => _inner.BuildSchemaDescriptionFromTable(schema);

    public string BuildOrchestrationPrompt(string userQuestion, string intro, string schema, string rules, string? chatSummaryText)
        => _inner.BuildOrchestrationPrompt(userQuestion, intro, schema, rules, chatSummaryText);

    public string BuildAgentPlanPrompt(
        string userQuestion,
        string intro,
        string schema,
        string rules,
        string? chatSummaryText,
        IReadOnlyCollection<AnalyticalMemoryContextItem>? analyticalMemory,
        IReadOnlyCollection<AgentDatasetDescriptor>? availableDatasets,
        string? planningIssue)
        => _inner.BuildAgentPlanPrompt(userQuestion, intro, schema, rules, chatSummaryText, analyticalMemory, availableDatasets, planningIssue);

    public string BuildSqlGenerationPrompt(
        string userQuestion,
        string schema,
        AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations,
        int defaultRowLimit)
        => _inner.BuildSqlGenerationPrompt(userQuestion, schema, step, priorObservations, defaultRowLimit);

    public string BuildObservationPrompt(string userQuestion, AgentExecutionStep step, string sql, string executionResult)
        => _inner.BuildObservationPrompt(userQuestion, step, sql, executionResult);

    public string BuildReasoningStepPrompt(
        string userQuestion,
        string schema,
        AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations,
        AgentInvestigationState investigation)
        => _inner.BuildReasoningStepPrompt(userQuestion, schema, step, priorObservations, investigation);

    public string BuildFinalAnswerPrompt(
        string userQuestion,
        IReadOnlyCollection<AgentStepObservation> observations,
        AgentInvestigationState investigation,
        FinalAnswerPresentationContext presentationContext)
        => _inner.BuildFinalAnswerPrompt(userQuestion, observations, investigation, presentationContext);

    internal static List<TableSchemaForPromptDto> ToPromptSchema(IEnumerable<TableSpec> tables)
    {
        var result = new List<TableSchemaForPromptDto>();
        long tableId = 1;
        long columnId = 1;

        foreach (var table in tables)
        {
            result.Add(new TableSchemaForPromptDto
            {
                Id = tableId++,
                Name = table.Name,
                Description = table.Description,
                Columns = table.Columns.Select(c => new ColumnSchemaForPromptDto
                {
                    Id = columnId++,
                    Name = c.Name,
                    Type = c.Type,
                    Description = c.Description,
                    IsPrimaryKey = c.PrimaryKey,
                    IsForeignKey = c.ForeignKey,
                    ReferenceTableName = c.ReferenceTableName,
                    ReferenceColumnName = c.ReferenceColumnName
                }).ToList()
            });
        }

        return result;
    }
}

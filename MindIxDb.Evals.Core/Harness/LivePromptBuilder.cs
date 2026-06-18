using MindIxDb.Application.Orchestration;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>Scoped-холдер варианта промпта для live-прогона (рычаг цикла улучшения).</summary>
public sealed class LiveRunContext
{
    public PromptVariant Variant { get; set; } = PromptVariant.Baseline;
}

/// <summary>
/// Декоратор над боевым PromptBuilder для live-режима. Переопределяет ТОЛЬКО BuildIntro
/// (из варианта промпта). Схема и всё остальное — реальные, через внутренний PromptBuilder.
/// </summary>
public sealed class LivePromptBuilder : IPromptBuilder
{
    private readonly PromptBuilder _inner;
    private readonly LiveRunContext _run;

    public LivePromptBuilder(PromptBuilder inner, LiveRunContext run)
    {
        _inner = inner;
        _run = run;
    }

    public string BuildIntro()
        => _run.Variant.IntroOverride ?? _inner.BuildIntro();

    public Task<string> BuildSchemaDescription(long projectId, long databaseId, Guid userId)
        => _inner.BuildSchemaDescription(projectId, databaseId, userId);

    public string BuildSchemaDescriptionFromTable(List<TableSchemaForPromptDto> schema)
        => _inner.BuildSchemaDescriptionFromTable(schema);

    public string BuildOrchestrationPrompt(string userQuestion, string intro, string schema, string rules, string? chatSummaryText)
        => _inner.BuildOrchestrationPrompt(userQuestion, intro, schema, rules, chatSummaryText);

    public string BuildAgentPlanPrompt(
        string userQuestion, string intro, string schema, string rules, string? chatSummaryText,
        IReadOnlyCollection<AnalyticalMemoryContextItem>? analyticalMemory,
        IReadOnlyCollection<AgentDatasetDescriptor>? availableDatasets,
        string? planningIssue)
        => _inner.BuildAgentPlanPrompt(userQuestion, intro, schema, rules, chatSummaryText, analyticalMemory, availableDatasets, planningIssue);

    public string BuildSqlGenerationPrompt(
        string userQuestion, string schema, AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations, int defaultRowLimit)
        => _inner.BuildSqlGenerationPrompt(userQuestion, schema, step, priorObservations, defaultRowLimit);

    public string BuildObservationPrompt(string userQuestion, AgentExecutionStep step, string sql, string executionResult)
        => _inner.BuildObservationPrompt(userQuestion, step, sql, executionResult);

    public string BuildReasoningStepPrompt(
        string userQuestion, string schema, AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations, AgentInvestigationState investigation)
        => _inner.BuildReasoningStepPrompt(userQuestion, schema, step, priorObservations, investigation);

    public string BuildFinalAnswerPrompt(
        string userQuestion, IReadOnlyCollection<AgentStepObservation> observations,
        AgentInvestigationState investigation, FinalAnswerPresentationContext presentationContext)
        => _inner.BuildFinalAnswerPrompt(userQuestion, observations, investigation, presentationContext);
}

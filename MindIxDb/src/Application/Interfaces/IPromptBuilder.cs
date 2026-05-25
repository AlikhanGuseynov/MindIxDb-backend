using MindIxDb.Application.Orchestration;

public interface IPromptBuilder
{
    string BuildIntro();
    Task<string> BuildSchemaDescription(long projectId, long databaseId, Guid userId);
    string BuildSchemaDescriptionFromTable(List<TableSchemaForPromptDto> schema);
    string BuildOrchestrationPrompt(string userQuestion, string intro, string schema, string rules, string? chatSummaryText);
    string BuildAgentPlanPrompt(
        string userQuestion,
        string intro,
        string schema,
        string rules,
        string? chatSummaryText,
        IReadOnlyCollection<AnalyticalMemoryContextItem>? analyticalMemory,
        IReadOnlyCollection<AgentDatasetDescriptor>? availableDatasets,
        string? planningIssue);
    string BuildSqlGenerationPrompt(
        string userQuestion,
        string schema,
        AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations,
        int defaultRowLimit);
    string BuildObservationPrompt(string userQuestion, AgentExecutionStep step, string sql, string executionResult);
    string BuildReasoningStepPrompt(
        string userQuestion,
        string schema,
        AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations,
        AgentInvestigationState investigation);
    string BuildFinalAnswerPrompt(
        string userQuestion,
        IReadOnlyCollection<AgentStepObservation> observations,
        AgentInvestigationState investigation,
        FinalAnswerPresentationContext presentationContext);
}

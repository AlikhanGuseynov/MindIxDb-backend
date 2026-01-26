public interface IPromptBuilder
{
    string BuildIntro(); // Кто ты
    Task<string> BuildSchemaDescription(long projectId, long databaseId, Guid userId);
    string BuildSchemaDescriptionFromTable(List<TableSchemaForPromptDto> schema);
    string BuildInstructions(string userQuestion); // Что нужно делать
    string BuildOrchestrationPrompt(string userQuestion, string intro, string schema, string rules, string? chatSummaryText);
}

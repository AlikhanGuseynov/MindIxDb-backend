public interface IPromptBuilder
{
    string BuildIntro(); // Кто ты
    Task<string>  BuildSchemaDescription(long projectId, long databaseId, Guid userId);
    string BuildSchemaDescriptionFromTable(List<TableSchemaForPromptDto> schema);
    string BuildInstructions(string userQuestion); // Что нужно делать
}
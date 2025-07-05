using System.Text;

public class PromptBuilder : IPromptBuilder
{
    private readonly IDatabaseService _databaseService;

    public PromptBuilder(
        IDatabaseService databaseService)
    {
        _databaseService = databaseService;
    }
    
    public string BuildIntro()
    {
        return "Ты — интеллектуальный SQL-ассистент. Ты помогаешь анализировать данные и строить SQL-запросы.";
    }
    
    public string BuildSchemaDescriptionFromTable(List<TableSchemaForPromptDto> schema)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Вот структура подключённой базы данных:");

        foreach (var table in schema)
        {
            sb.AppendLine($"\nТаблица `{table.Name}`:");
            foreach (var col in table.Columns)
            {
                var pk = col.IsPrimaryKey ? " [PK]" : "";
                var fk = col.IsForeignKey ? $" [FK → {col.ReferenceTableId}.{col.ReferenceColumnId}]" : "";
                sb.AppendLine($" - {col.Name} ({col.Type}){pk}{fk}");
            }
        }

        return sb.ToString();
    }
    
    public async Task<string> BuildSchemaDescription(long projectId, long databaseId, Guid userId)
    {
        List<TableSchemaForPromptDto> schema = await _databaseService.GetSchemaForPromptAsync(projectId, databaseId, userId);
        
        return BuildSchemaDescriptionFromTable(schema);
    }

    public string BuildInstructions()
    {
        return """
               Твоя задача:
               1. Понимать, что хочет пользователь.
               2. Генерировать SQL-запрос, основанный на схеме.
               3. Использовать только таблицы и поля из схемы.
               4. Не выдумывать таблицы, которых нет.
               5. Писать запросы под PostgreSQL (если не указано иное).
               """;
    }

}
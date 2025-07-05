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
                var fk = col.IsForeignKey && !string.IsNullOrEmpty(col.ReferenceTableName) && !string.IsNullOrEmpty(col.ReferenceColumnName)
                    ? $" [FK → {col.ReferenceTableName}.{col.ReferenceColumnName}]"
                    : "";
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

    public string BuildInstructions(string userQuestion)
    {
        return $"""
                Пользователь задал вопрос:
                "{userQuestion}"

                Твоя задача — сгенерировать корректный SQL-запрос на PostgreSQL, чтобы ответить на этот вопрос.

                Правила:
                1. Используй только таблицы и поля из схемы.
                2. Не выдумывай сущности, которых нет.
                3. Запрос должен быть валидным SQL под PostgreSQL.
                4. Если нужно — добавь фильтрацию, сортировку, группировку и агрегации.
                5. Верни только SQL-запрос, без пояснений.
                """;
    }


}
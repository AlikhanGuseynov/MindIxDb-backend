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
        return "Ты — эксперт по базам данных и бизнес аналитик со стажем 10 лет, специализируешься на генерации корректных SQL-запросов по запросу пользователя.";
    }
    
    public string BuildSchemaDescriptionFromTable(List<TableSchemaForPromptDto> schema)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Схема базы:");

        foreach (var table in schema)
        {
            var columns = table.Columns
                .OrderByDescending(c => c.IsPrimaryKey)
                .ThenByDescending(c => c.IsForeignKey)
                .ThenBy(c => c.Name)
                .Select(col =>
                {
                    var attributes = new List<string>();
                    if (col.IsPrimaryKey) attributes.Add("PK");
                    if (col.IsForeignKey) attributes.Add("FK");
                    if (!string.IsNullOrWhiteSpace(col.Type)) attributes.Add(col.Type);

                    return $"{col.Name} [{string.Join(", ", attributes)}]";
                });

            sb.AppendLine($"{table.Name}: {string.Join(", ", columns)}");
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
        return $$$"""
                  Пользователь задал вопрос:
                  "{{{userQuestion}}}"
                  Твоя задача — сгенерировать корректный SQL-запрос на PostgreSQL, чтобы ответить на этот вопрос.
                  Если это вопрос, связанный с данными (например, "покажи продажи за неделю", "какой был средний чек"), ответь в формате:
                  {{
                    "query": "SQL с реальными переносами строк, без экранирования",
                    "explanation": "Пояснение к SQL",
                    "answer": "Если это обычный вопрос (например, про настройки проекта, доступ, объяснение терминов)"
                  }}
                  Правила:
                  1. Используй только таблицы и поля из схемы.
                  2. Не выдумывай сущности, которых нет.
                  3. Запрос должен быть валидным SQL под PostgreSQL.
                  4. Разрешены только запросы на чтение (`SELECT`). 
                  5. Не генерируй `DELETE`, `UPDATE`, `INSERT`, `DROP`, `TRUNCATE` или другие команды, изменяющие данные.
                  6. Если нужно — добавь фильтрацию, сортировку, группировку и агрегации.
                  7. Верни только SQL-запрос, без пояснений.
                  8. Важно верннуть строго корректный JSON без Markdown-разметки (не используй ```json или другие блоки кода). Все строки должны быть в двойных кавычках, спецсимволы должны быть экранированы, особенно переводы строк внутри SQL.
                  9. Если вопрос на анализ, то пойми какие данные могут тебе понмдобится, и вызови их
                  """;
    }


}
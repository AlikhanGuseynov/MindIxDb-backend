using System.Text;

public class PromptBuilder : IPromptBuilder
{
    private readonly ISchemaRevisionService _schemaRevisionService;

    public PromptBuilder(
        ISchemaRevisionService schemaRevisionService)
    {
        _schemaRevisionService = schemaRevisionService;
    }

    public string BuildIntro()
    {
        return """
Ты — эксперт по базам данных и бизнес аналитик со стажем 10 лет, специализируешься на генерации корректных SQL-запросов по запросу пользователя.
""";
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
        var schema = await _schemaRevisionService.GetSchemaForPromptAsync(projectId, databaseId, userId);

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

    public string BuildOrchestrationPrompt(string userQuestion, string intro, string schema, string rules, string? chatSummaryText)
    {
        var summaryBlock = string.IsNullOrWhiteSpace(chatSummaryText)
            ? string.Empty
            : $$$"""
                 -- DIALOG CONTEXT --
                 Контекст диалога (кратко):
                 {{{chatSummaryText}}}

                 """;

        return $$$"""

        {{{intro}}}
        
        -- RULES --
        {{{rules}}}

        -- PROJECT SCHEMA --
        {{{schema}}}

        {{{summaryBlock}}}

        СФОРМИРУЙ СТРОГИЙ JSON БЕЗ ТЕКСТА ВНЕ JSON ПО СХЕМЕ.
Схема — это список шагов (actions), которые нужно выполнить, чтобы ответить на вопрос пользователя. Каждый шаг описывает тип действия и аргументы для него.
Используй схему, чтобы:
Разбить задачу пользователя на последовательность шагов.
Выбрать правильные типы шагов:
ExecuteSql — если нужно получить данные из базы.
BuildChart - build a chart spec from ExecuteSql data.
Explain — чтобы объяснить результат SQL.
Summarize — чтобы сделать итоговое резюме из нескольких шагов.
Answer — чтобы дать простой текстовый ответ без SQL.

BuildChart args example:
{
  "sourceStepId": "s1",
  "chartType": "line",
  "encoding": { "x": "date", "y": ["value"], "series": "category" },
  "options": { }
}
chartType must be one of: line, bar, pie, area.
encoding.x and encoding.y must reference dataset columns.
Передавать в args всё, что нужно для выполнения шага.
Если шаг зависит от результата предыдущего, передавай sourceStepId или use.

        {
          "version": "1.0",
                    "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT ...", "rowLimit": 200 } },
            { "id": "s2", "type": "BuildChart", "args": { "sourceStepId": "s1", "chartType": "line", "encoding": { "x": "date", "y": ["value"] } } },
            { "id": "s3", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s4", "type": "Summarize", "args": { "use": ["s1", "s2", "s3"] } },
            { "id": "s5", "type": "Answer", "args": { "question": "..." } }
          ]
        }

           ТРЕБОВАНИЯ:
           - Только SELECT, никаких DML/DDL.
           - Всегда добавляй LIMIT.
           - Если не хватает данных, предложи самый безопасный запрос‑заготовку.
           - Ответь СТРОГИМ JSON.
           - Важно верннуть строго корректный JSON без Markdown-разметки (не используй ```json или другие блоки кода). Все строки должны быть в двойных кавычках, спецсимволы должны быть экранированы, особенно переводы строк внутри SQL.

           
           ВОПРОС ПОЛЬЗОВАТЕЛЯ:
           {{{userQuestion}}}
           
""";
    }
}

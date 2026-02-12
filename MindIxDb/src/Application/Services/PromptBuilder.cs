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
        sb.AppendLine();

        foreach (var table in schema)
        {
            var tableHeader = table.Name;
            if (!string.IsNullOrWhiteSpace(table.DisplayName))
                tableHeader += $" ({table.DisplayName})";
            if (!string.IsNullOrWhiteSpace(table.Description))
                tableHeader += $": {table.Description}";

            sb.AppendLine(tableHeader);

            var sortedColumns = table.Columns
                .OrderByDescending(c => c.IsPrimaryKey)
                .ThenByDescending(c => c.IsForeignKey)
                .ThenBy(c => c.Name);

            foreach (var col in sortedColumns)
            {
                var attributes = new List<string>();
                if (col.IsPrimaryKey) attributes.Add("PK");
                if (col.IsForeignKey) attributes.Add("FK");
                if (!string.IsNullOrWhiteSpace(col.Type)) attributes.Add(col.Type);

                var colLine = $"  - {col.Name}";
                if (!string.IsNullOrWhiteSpace(col.DisplayName))
                    colLine += $" ({col.DisplayName})";
                colLine += $" [{string.Join(", ", attributes)}]";
                if (!string.IsNullOrWhiteSpace(col.Description))
                    colLine += $": {col.Description}";

                sb.AppendLine(colLine);
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }


    public async Task<string> BuildSchemaDescription(long projectId, long databaseId, Guid userId)
    {
        var schema = await _schemaRevisionService.GetSchemaForPromptAsync(projectId, databaseId, userId);

        return BuildSchemaDescriptionFromTable(schema);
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
ExecuteSql — если нужно получить данные из базы (ОДИН SELECT на шаг, без комментариев).
BuildChart - build a chart spec from ExecuteSql data.
Explain — чтобы объяснить результат SQL (ОБЯЗАТЕЛЕН после каждого ExecuteSql).
Summarize — используется ТОЛЬКО после выполнения одного или нескольких аналитических шагов (ExecuteSql, BuildChart, Explain). Делает итоговое бизнес-резюме на основе полученных данных. Обязателен как последний шаг плана, если в плане был хотя бы один ExecuteSql.
Text — используется, если запрос пользователя не требует получения данных из базы (приветствие, благодарность, уточнение, small talk, общие вопросы). Не может использовать sourceStepId или use. Не допускается совместно с ExecuteSql. Если в плане нет ни одного ExecuteSql, план должен состоять из одного шага типа "Text".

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
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s3", "type": "BuildChart", "args": { "sourceStepId": "s1", "chartType": "line", "encoding": { "x": "date", "y": ["value"] } } },
            { "id": "s4", "type": "Summarize", "args": { "use": ["s1", "s2", "s3"] } },
            { "id": "s5", "type": "Text", "args": { "text": "ответ" } }
          ]
        }

            ИНТЕРПРЕТАЦИЯ ВОПРОСА ПОЛЬЗОВАТЕЛЯ:
            - Пользователь может описывать методологию ("STEP 0..STEP 5", "сначала составь план", "работай по этапам").
            - Это НЕ означает, что нужно возвращать только Text или "план для плана".
            - Ты ОБЯЗАН преобразовать методологию пользователя в исполнимые шаги нашей схемы:
              - STEP 0 (CONTEXT) → шаг Explain (без sourceStepId) с краткой формулировкой задачи.
              - STEP 1..3 → пары ExecuteSql + Explain (и при необходимости BuildChart).
              - STEP 4..5 → учитывай в Summarize как инсайты/рекомендации на основе данных.
            - Если запрос аналитический (анализ, динамика, причины, топ, сравнение, метрики) → план ОБЯЗАН содержать ExecuteSql.
            - В аналитическом запросе ЗАПРЕЩЕНО возвращать план из одного шага Text.


           ТРЕБОВАНИЯ:
           - Только SELECT, никаких DML/DDL. ОДИН SELECT statement на шаг ExecuteSql, без многострочных скриптов, без комментариев в SQL.
           - Всегда добавляй LIMIT к SELECT запросам.
           - ОБЯЗАТЕЛЬНО: последний шаг плана должен быть типа "Summarize".
           - ОБЯЗАТЕЛЬНО: после каждого шага "ExecuteSql" должен следовать шаг "Explain" (или "Summarize", если это последний SQL).
           - НЕ используй тип "Answer" — он ЗАПРЕЩЁН.
           - Если не хватает данных, предложи самый безопасный запрос‑заготовку.
           - Ответь СТРОГИМ JSON.
           - Важно верннуть строго корректный JSON без Markdown-разметки (не используй ```json или другие блоки кода). Все строки должны быть в двойных кавычках, спецсимволы должны быть экранированы, особенно переводы строк внутри SQL.
           - Если вопрос не требует данных из БД (привет/спасибо/уточнение/small talk), НЕ используй ExecuteSql/BuildChart. Верни ровно 1 шаг Text с args.text.
           - ExecuteSql разрешён только если пользователь просит данные/метрики/список/фильтр/агрегацию.
           
           ВОПРОС ПОЛЬЗОВАТЕЛЯ:
           {{{userQuestion}}}
           
""";
    }
}

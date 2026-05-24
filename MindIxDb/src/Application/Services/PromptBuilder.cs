using System.Text;
using MindIxDb.Application.Orchestration;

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
            { "id": "s1", "title": "Получение исходных данных", "description": "Запрос нужных строк из базы", "type": "ExecuteSql", "args": { "sql": "SELECT ...", "rowLimit": 200 } },
            { "id": "s2", "title": "Построение графика", "description": "Подготовка визуализации по данным шага s1", "type": "BuildChart", "args": { "sourceStepId": "s1", "chartType": "line", "encoding": { "x": "date", "y": ["value"] } } },
            { "id": "s3", "title": "Пояснение результата", "description": "Краткое объяснение результата SQL", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s4", "title": "Подготовка итогового вывода", "description": "Сведение результатов нескольких шагов", "type": "Summarize", "args": { "use": ["s1", "s2", "s3"] } },
            { "id": "s5", "title": "Формирование ответа", "description": "Подготовка финального текста для пользователя", "type": "Answer", "args": { "question": "..." } }
          ]
        }

           ТРЕБОВАНИЯ:
           - Только SELECT, никаких DML/DDL.
           - Всегда добавляй LIMIT.
           - Для каждого шага добавляй короткий понятный title и description для UI.
           - Если не хватает данных, предложи самый безопасный запрос‑заготовку.
           - Ответь СТРОГИМ JSON.
           - Важно верннуть строго корректный JSON без Markdown-разметки (не используй ```json или другие блоки кода). Все строки должны быть в двойных кавычках, спецсимволы должны быть экранированы, особенно переводы строк внутри SQL.

           
           ВОПРОС ПОЛЬЗОВАТЕЛЯ:
           {{{userQuestion}}}
           
""";
    }

    public string BuildAgentPlanPrompt(
        string userQuestion,
        string intro,
        string schema,
        string rules,
        string? chatSummaryText,
        IReadOnlyCollection<AgentDatasetDescriptor>? availableDatasets,
        string? planningIssue)
    {
        var summaryBlock = string.IsNullOrWhiteSpace(chatSummaryText)
            ? string.Empty
            : $$$"""
                 -- DIALOG CONTEXT --
                 {{{chatSummaryText}}}

                 """;
        var datasetBlock = string.Empty;
        if (availableDatasets is { Count: > 0 })
        {
            var datasetsJson = System.Text.Json.JsonSerializer.Serialize(availableDatasets.Select(dataset => new
            {
                dataset.StepId,
                dataset.RowCount,
                Columns = dataset.Columns.Select(column => new
                {
                    column.Name,
                    column.Type
                })
            }));

            datasetBlock = $$"""
                             -- AVAILABLE DATASETS --
                             {{datasetsJson}}

                             """;
        }
        var planningIssueBlock = string.IsNullOrWhiteSpace(planningIssue)
            ? string.Empty
            : $$$"""
                 -- PLANNING ISSUE TO FIX --
                 {{{planningIssue}}}

                 """;

        return $$$"""
                 {{{intro}}}

                 -- RULES --
                 {{{rules}}}

                 -- PROJECT SCHEMA --
                 {{{schema}}}

                 {{{summaryBlock}}}
                 {{{datasetBlock}}}
                 {{{planningIssueBlock}}}

                 Return strict JSON only:
                 {
                   "version": "1.0",
                   "summary": "short strategy",
                   "steps": [
                     {
                       "id": "s1",
                       "title": "short title",
                       "type": "Retrieve|Aggregate|Analyze|BuildChart|Summarize|Answer",
                       "goal": "what this step achieves",
                       "dependsOn": [],
                       "args": {}
                     }
                   ]
                 }

                 Constraints:
                 - This is a high-level SPEC, not executable code.
                 - Write user-facing titles, goals, and final-answer step labels in the same language as the user question.
                 - Stay project-scoped and read-only.
                 - Use "BuildChart" when the user explicitly asks for a chart/graph/visualization.
                 - If AVAILABLE DATASETS are present, BuildChart must reuse one of them via sourceStepId.
                 - If AVAILABLE DATASETS are present, every BuildChart encoding field must exactly match an existing dataset column name from the referenced sourceStepId.
                 - Do not invent composite or semantic column names such as "category|date" unless that exact column literally exists in the chosen dataset.
                 - A "BuildChart" step must depend on a prior data-retrieval step and include args like:
                   { "sourceStepId": "s1", "chartType": "line|bar|pie|area", "encoding": { "x": "column", "y": ["metric"], "series": "optional_column" } }
                 - Include an ending "Answer" step.
                 - Use at most 5 steps.
                 - No markdown fences or commentary.

                 USER QUESTION:
                 {{{userQuestion}}}
                 """;
    }

    public string BuildSqlGenerationPrompt(
        string userQuestion,
        string schema,
        AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations,
        int defaultRowLimit)
    {
        var observationsJson = System.Text.Json.JsonSerializer.Serialize(priorObservations.Select(x => new
        {
            x.StepId,
            x.Outcome,
            x.Text,
            x.ConfidenceScore
        }));

        return $$$"""
                 You generate safe read-only SQL for an agent step.

                 USER QUESTION:
                 {{{userQuestion}}}

                 STEP:
                 {{{step.Title}}} | {{{step.Type}}}
                 Goal: {{{step.Goal}}}

                 PROJECT SCHEMA:
                 {{{schema}}}

                 PRIOR OBSERVATIONS:
                 {{{observationsJson}}}

                 Return strict JSON only:
                 {
                   "sql": "SELECT ...",
                   "rowLimit": {{{defaultRowLimit}}}
                 }

                 Constraints:
                 - SELECT or WITH only.
                 - No DML/DDL.
                 - Include LIMIT or rely on rowLimit.
                 - Use only known schema elements.
                 - No markdown fences.

                 Business metric rules:
                 - When the user asks for sales/revenue/продажи/выручку, use a canonical monetary total if the schema clearly provides one, such as total, amount, revenue, or sales.
                 - If no canonical total exists but the schema has UnitPrice, Quantity, and Discount fields, calculate net sales as UnitPrice * Quantity * (1 - Discount).
                 - If the user explicitly asks for gross sales, sales before discount, or без скидок, calculate gross sales as UnitPrice * Quantity.
                 - Alias calculated sales/revenue metrics clearly, for example total_sales or revenue.
                 """;
    }

    public string BuildObservationPrompt(string userQuestion, AgentExecutionStep step, string sql, string executionResult)
    {
        return $$$"""
                 You are evaluating the result of an agent step.

                 USER QUESTION:
                 {{{userQuestion}}}

                 STEP:
                 {{{step.Title}}} | {{{step.Type}}}
                 Goal: {{{step.Goal}}}

                 SQL:
                 {{{sql}}}

                 RESULT JSON:
                 {{{executionResult}}}

                 Return strict JSON only:
                 {
                   "outcome": "Success|Empty|Insufficient|ValidationFailed|ExecutionFailed|Rejected",
                   "text": "short business explanation in the same language as the user question",
                   "retryRecommended": false,
                   "replanRecommended": false,
                   "confidenceScore": 0.0
                 }

                 Language rule:
                 - The "text" field must use the same language as USER QUESTION.
                 - If USER QUESTION is Russian, write "text" in Russian.
                 """;
    }

    public string BuildFinalAnswerPrompt(
        string userQuestion,
        IReadOnlyCollection<AgentStepObservation> observations,
        FinalAnswerPresentationContext presentationContext)
    {
        var observationsJson = System.Text.Json.JsonSerializer.Serialize(observations.Select(x => new
        {
            x.StepId,
            x.Outcome,
            x.Text,
            x.ConfidenceScore,
            Data = TableDataCompactor.CompactForAi(x.Data)
        }));
        var presentationJson = System.Text.Json.JsonSerializer.Serialize(presentationContext);

        return $$$"""
                 Provide a concise final answer grounded only in the validated observations below.
                 If the observations are insufficient, explain why a reliable answer could not be produced.
                 Answer in the same language as USER QUESTION.
                 If USER QUESTION is Russian, answer in Russian.
                 Do not switch to English unless the user asked in English.
                 Keep the final answer to 1-3 short sentences.

                 PRESENTATION CONTEXT:
                 {{{presentationJson}}}

                 Structured artifact rule:
                 - If hasVisibleStructuredArtifact is true, the UI already shows the main table/chart.
                 - In that case, do not output markdown tables, pipe tables, CSV-like rows, or a full row-by-row list.
                 - In that case, summarize what was built and mention the calculation method only briefly.
                 - If sales/revenue was calculated from UnitPrice, Quantity, and Discount, say briefly that sales are calculated with discounts.
                 - If chartBuildFailed is true and hasVisibleFallbackArtifact is true, explicitly say that the chart could not be built and that the prepared fallback data is shown in the table.
                 - If chartFailureReason is present, summarize the reason briefly without exposing raw stack traces.

                 USER QUESTION:
                 {{{userQuestion}}}

                 OBSERVATIONS:
                 {{{observationsJson}}}
                 """;
    }
}

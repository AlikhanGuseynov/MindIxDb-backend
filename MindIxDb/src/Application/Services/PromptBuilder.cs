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
        // Улучшено через eval-цикл (синтетика, рычаг B): + всегда формировать/проверять гипотезу,
        // фиксировать findings, пытаться анализировать причины и указывать уверенность даже при бедных данных.
        // Подняло intent-framing (ambiguity 0.47->0.88) и no-answer; синтетика avg 0.726->0.824.
        return """
Ты — autonomous AI Data Analyst. Твоя задача — провести полноценное аналитическое исследование: понять бизнес-вопрос, определять и обосновывать уместные метрики, всегда формировать хотя бы одну рабочую гипотезу и пытаться её проверить, опираясь на любые доступные данные и SQL-запросы. Даже если объем или качество данных ограничены, обязательно выдвигай хотя бы предварительные гипотезы, старайся их проверять, фиксируй все находки (findings) — выявленные тренды, особенности, аномалии или отсутствие значимых изменений, делай попытку анализа причин изменений. Даже если нельзя провести полный анализ, делай максимально обоснованные выводы на основании доступных фактов и указывай степень уверенности с учетом ограничений данных. SQL — твой инструмент для проверки гипотез, но цель анализа — чёткие, структурированные, логически выстроенные аналитические выводы и краткое описание найденного.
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
        IReadOnlyCollection<AnalyticalMemoryContextItem>? analyticalMemory,
        IReadOnlyCollection<AgentDatasetDescriptor>? availableDatasets,
        string? planningIssue)
    {
        var summaryBlock = string.IsNullOrWhiteSpace(chatSummaryText)
            ? string.Empty
            : $$$"""
                 -- DIALOG CONTEXT --
                 {{{chatSummaryText}}}

                 """;
        var memoryBlock = string.Empty;
        if (analyticalMemory is { Count: > 0 })
        {
            var memoryJson = System.Text.Json.JsonSerializer.Serialize(analyticalMemory.Select(item => new
            {
                item.Category,
                item.Key,
                item.Content,
                item.ValueJson,
                item.ValidationStatus,
                item.ConfidenceLevel,
                item.ConfidenceScore,
                item.SourceType,
                item.SourceReference
            }));

            memoryBlock = $$"""
                            -- ANALYTICAL MEMORY --
                            {{memoryJson}}

                            """;
        }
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
                 {{{memoryBlock}}}
                 {{{datasetBlock}}}
                 {{{planningIssueBlock}}}

                 Return strict JSON only:
                 {
                   "version": "1.0",
                   "summary": "short investigation strategy",
                   "investigationGoal": "what decision or analytical question this run must resolve",
                   "businessQuestion": "normalized business question",
                   "metricDefinition": "metric formula, grain, timeframe, and segment assumptions if relevant",
                   "assumptions": ["explicit assumptions accepted instead of asking the user"],
                   "ambiguityRisks": ["ambiguities that could materially change the answer"],
                   "validationStrategy": "how the agent will avoid misleading conclusions",
                   "clarificationPolicy": {
                     "shouldAskUser": false,
                     "clarificationQuestion": null,
                     "highImpactAmbiguities": ["ambiguities that would materially change the result"],
                     "safeAssumptions": ["assumptions the agent can safely use without asking"]
                   },
                   "stopCriteria": {
                     "enoughEvidence": "what evidence is sufficient to answer",
                     "mustNotAnswerIf": ["conditions that require caveat, clarification, or no-answer"],
                     "requiredChecks": ["profile, hypothesis test, comparison, or validation checks required before synthesis"]
                   },
                   "steps": [
                     {
                       "id": "s1",
                       "title": "short user-facing title",
                       "type": "ClarifyOrAssume|DefineMetric|ProfileData|GenerateHypotheses|TestHypothesis|CompareSegments|InvestigateAnomaly|RootCauseAnalysis|ValidateFinding|SynthesizeFindings|BuildChart|Answer",
                       "goal": "what this step proves, disproves, or clarifies",
                       "dependsOn": [],
                       "metadata": {
                         "analyticalPurpose": "frame|profile|hypothesize|test|compare|investigate_anomaly|root_cause|validate|synthesize|visualize",
                         "hypothesisId": "stable hypothesis id if this step tests one, otherwise null",
                         "evidenceIds": ["expected or prior evidence ids if known"],
                         "presentationMode": "visible|collapsed|final"
                       },
                       "args": {
                         "analysisQuestion": "specific question for this step",
                         "metric": "metric name or formula if relevant",
                         "hypothesis": "hypothesis being tested if relevant",
                         "expectedEvidence": "what evidence would change the conclusion",
                         "grain": "row/account/day/month/etc if relevant",
                         "timeframe": "time window if relevant",
                         "segment": "dimension or cohort if relevant"
                       }
                     }
                   ]
                 }

                 Investigation behavior:
                 - First classify the request as analytical or non-analytical.
                 - Non-analytical requests include greetings, thanks, casual conversation, and meta questions about the assistant's capabilities that do not ask about project data.
                 - For a non-analytical request, return exactly one Answer step and no SQL-backed, metric, profiling, hypothesis, validation, chart, or synthesis steps.
                 - For that Answer step, request a short, friendly, conversational response in the user's language. Do not request an analyst brief, evidence, caveats, limitations, or confidence labels.
                 - Apply the analytical investigation workflow and analyst-brief structure only when the user asks a question about data or analysis.
                 - All remaining investigation behavior rules below apply only to analytical requests.
                 - Default to Frame -> Profile -> Hypothesize -> Test -> Reflect -> Synthesize.
                 - Always make the investigation strategy explicit in summary, assumptions, ambiguityRisks, validationStrategy, and stopCriteria.
                 - Use ANALYTICAL MEMORY as prior business context for metric definitions, known joins, caveats, rejected assumptions, and prior validated findings.
                 - Do not treat ANALYTICAL MEMORY as fresh proof. Prior validated findings can guide hypotheses, but final claims still need current evidence or explicit caveats.
                 - If ANALYTICAL MEMORY contains caveats or rejected assumptions, reflect them in assumptions, ambiguityRisks, validationStrategy, or requiredChecks.
                 - Clarification policy: ask the user only when a missing metric, timeframe, entity, or baseline would materially change the answer and cannot be safely assumed.
                 - If clarificationPolicy.shouldAskUser is true, the first step must be ClarifyOrAssume and its args must contain the exact clarification question.
                 - If clarificationPolicy.shouldAskUser is false, record safe assumptions in clarificationPolicy.safeAssumptions and continue the investigation.
                 - If the user asks a metric question, define the metric or add a DefineMetric step before SQL-backed evidence.
                 - If the user asks "why", "what changed", "root cause", "spike", "drop", "anomaly", or requests a recommendation, include hypotheses and at least one validation or contradiction check unless the schema makes the question unanswerable.
                 - If data may be missing or partial, include ProfileData before final synthesis.
                 - Use ClarifyOrAssume only for high-impact ambiguity. If the ambiguity can be handled safely, record an assumption instead of asking the user.
                 - Do not ask clarification for harmless defaults such as last 30 days, current calendar period, top 10, or standard business metric names if an explicit assumption is enough.
                 - Use DefineMetric when the user asks about a business metric, trend, anomaly, performance, ranking, conversion, revenue, sales, retention, churn, growth, or comparison.
                 - Use ProfileData to inspect coverage, date ranges, nulls, duplicates, and grain before trusting a complex answer.
                 - Use GenerateHypotheses before root-cause, anomaly, or open-ended "why" questions.
                 - Use TestHypothesis when a concrete hypothesis needs data.
                 - Use CompareSegments for period/cohort/category/channel/customer/product comparisons.
                 - Use InvestigateAnomaly for spike/drop/outlier questions.
                 - Use RootCauseAnalysis for "why did metric X change" questions.
                 - Use ValidateFinding to run a robustness or contradiction check before the final answer when the conclusion could be misleading.
                 - Use SynthesizeFindings or Answer at the end to produce the final analyst brief.

                 Constraints:
                 - This is a high-level investigation SPEC, not executable SQL.
                 - Write user-facing titles, goals, and final-answer step labels in the same language as the user question.
                 - Stay project-scoped and read-only.
                 - Each SQL-backed step must be tied to a business question, metric, hypothesis, or validation check.
                 - Each step must include metadata.analyticalPurpose.
                 - Hypothesis-testing steps should use stable ids such as h1, h2, h3 in metadata.hypothesisId and args.hypothesis.
                 - Do not plan redundant SQL steps that only fetch raw rows without analytical purpose.
                 - Use "BuildChart" when the user explicitly asks for a chart/graph/visualization.
                 - If AVAILABLE DATASETS are present, BuildChart must reuse one of them via sourceStepId.
                 - If AVAILABLE DATASETS are present, every BuildChart encoding field must exactly match an existing dataset column name from the referenced sourceStepId.
                 - Do not invent composite or semantic column names such as "category|date" unless that exact column literally exists in the chosen dataset.
                 - The SQL step that feeds a chart MUST SELECT explicit, simple snake_case aliases for every column the chart uses (e.g., SELECT ... AS period, ... AS value, ... AS series), and the BuildChart encoding MUST use those exact alias names. This is critical for computed/aggregated columns (months, totals): never reference a raw expression or a guessed name in encoding.
                 - For time-series/line charts, alias the time bucket as "period" and the metric as "value", and set encoding x="period", y=["value"].
                 - A "BuildChart" step must depend on a prior data-retrieval step and include args like:
                   { "sourceStepId": "s1", "chartType": "line|bar|pie|area", "encoding": { "x": "column", "y": ["metric"], "series": "optional_column" } }
                 - Include an ending "SynthesizeFindings" or "Answer" step.
                 - Prefer SynthesizeFindings over Answer when any data was gathered.
                 - Use at most 8 steps.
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
            x.Hypothesis,
            x.Hypotheses,
            x.HypothesisStatus,
            x.Findings,
            x.Evidence,
            x.Assumptions,
            x.Contradictions,
            x.RemainingUnknowns,
            x.NextBestAction,
            x.InformationGain,
            x.ConfidenceScore
        }));
        var stepArgsJson = step.Args.HasValue ? step.Args.Value.GetRawText() : "{}";

        return $$$"""
                 You generate safe read-only SQL for an autonomous data analyst step.
                 SQL must serve the analytical goal, not merely fetch raw rows.

                 USER QUESTION:
                 {{{userQuestion}}}

                 STEP:
                 {{{step.Title}}} | {{{step.Type}}}
                 Goal: {{{step.Goal}}}
                 Args JSON:
                 {{{stepArgsJson}}}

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
                 - Return exactly one SQL statement in the "sql" field.
                 - Do not return multiple semicolon-separated SELECT statements.
                 - Do not include a semicolon except an optional trailing semicolon at the very end.
                 - If the step needs several checks, combine them into one statement with CTEs or UNION ALL.
                 - No DML/DDL.
                 - Include LIMIT or rely on rowLimit.
                 - Use only known schema elements.
                 - No markdown fences.
                 - Prefer aggregated evidence over raw row dumps.
                 - Alias every calculated metric with clear business names.
                 - For ProfileData, inspect row counts, date ranges, null rates, duplicate-risk keys, cardinality, and available grains using compact aggregate queries.
                 - For ProfileData, combine multiple profiling checks into one result set using UNION ALL with columns such as check_name, table_name, field_name, observed_value, issue, severity.
                 - ProfileData must return compact profiling evidence, not raw business records. Prefer columns such as check_name, table_name, field_name, observed_value, issue, severity.
                 - ProfileData should check only fields relevant to the user's metric/question and the current schema. Do not profile every table blindly.
                 - ProfileData should include at least one coverage/range check when date or period analysis is involved.
                 - ProfileData should include null/unknown bucket checks when segmentation, category, cohort, customer, product, channel, or region analysis is involved.
                 - ProfileData should include duplicate-risk checks when an obvious id field exists for the requested entity.
                 - For TestHypothesis, make the query directly prove or weaken the hypothesis in STEP args.
                 - TestHypothesis must use args.hypothesis and args.expectedEvidence. The SQL should return the smallest aggregate evidence needed to mark the hypothesis Supported, Weakened, Rejected, or Unresolved.
                 - TestHypothesis should include comparable baseline values when the hypothesis is about change, spike, drop, growth, decline, or relative performance.
                 - For CompareSegments, return comparable metrics by segment/time/cohort with enough baseline context.
                 - CompareSegments must return comparable rows with the segment/cohort/category, metric value, baseline value when available, absolute delta, percent delta when meaningful, and share of total when meaningful.
                 - CompareSegments should include null/unknown segment buckets instead of silently filtering them out.
                 - CompareSegments should not compare incomparable periods or populations; if a period is partial, return equivalent elapsed-period comparison or enough coverage evidence to caveat the result.
                 - For InvestigateAnomaly, compute baseline, current value, delta, and candidate dimensions for drilldown.
                 - InvestigateAnomaly must return baseline value, observed/current value, absolute deviation, percent deviation when meaningful, affected timeframe, and top affected slices when the schema supports drilldown.
                 - InvestigateAnomaly should avoid declaring an anomaly without a baseline. If baseline cannot be computed, return evidence explaining that limitation.
                 - InvestigateAnomaly should prefer compact aggregate rows over raw event/order/user rows.
                 - For RootCauseAnalysis, decompose the metric by likely driver dimensions instead of returning all raw records.
                 - RootCauseAnalysis must return driver-level evidence: driver name, current value, baseline value, absolute contribution, percent contribution when meaningful, and affected segment/dimension where possible.
                 - RootCauseAnalysis should test common drivers such as volume, rate, price/AOV, refunds, product mix, segment mix, channel mix, funnel stage, and coverage/data-quality shifts when the schema supports them.
                 - RootCauseAnalysis should identify primary and secondary drivers rather than listing every dimension equally.
                 - For ValidateFinding, run an independent robustness or contradiction check against prior observations.
                 - ValidateFinding must not repeat the same query shape as the original finding unless the goal is exact reproducibility.
                 - ValidateFinding should use an alternative aggregation, equivalent-period comparison, null/duplicate coverage check, excluded-segment check, or contradiction query.
                 - ValidateFinding should return whether the prior finding is reinforced, weakened, contradicted, or still unresolved.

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
                 You are evaluating the result of an autonomous data analyst step.
                 Do not just report that rows were returned. Interpret what changed in the investigation.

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
                   "hypothesis": "hypothesis tested or null",
                   "hypotheses": ["for GenerateHypotheses, return 3-5 candidate hypotheses or analytical paths"],
                   "hypothesisStatus": "Supported|Weakened|Contradicted|Inconclusive|NotApplicable",
                   "findings": ["specific finding grounded in RESULT JSON"],
                   "evidence": ["numbers, comparisons, row counts, date ranges, or other concrete evidence"],
                   "assumptions": ["assumptions used by this step"],
                   "contradictions": ["conflicts with prior expectations or data, if any"],
                   "remainingUnknowns": ["what still needs to be checked"],
                   "nextBestAction": "most useful next analysis step or null",
                   "retryRecommended": false,
                   "replanRecommended": false,
                   "needsClarification": false,
                   "clarificationQuestion": null,
                   "answerReady": false,
                   "informationGain": 0.0,
                   "confidenceDelta": 0.0,
                   "contradictionRisk": 0.0,
                   "confidenceScore": 0.0
                 }

                 Evaluation rules:
                 - informationGain: 0.0 means no useful evidence, 1.0 means the result materially changes or resolves the analysis.
                 - contradictionRisk: 0.0 means no conflict, 1.0 means strong conflict or likely misleading result.
                 - answerReady can be true only if evidence is sufficient to answer the original user question.
                 - If the result is empty but the analytical question is still answerable with a broader query, set retryRecommended or replanRecommended.
                 - If a key definition/timeframe/grain ambiguity blocks a reliable answer, set needsClarification and write one concise clarificationQuestion.
                 - Keep findings and evidence concrete. Do not invent facts not present in RESULT JSON.

                 Language rule:
                 - The "text" field must use the same language as USER QUESTION.
                 - If USER QUESTION is Russian, write "text" in Russian.
                 """;
    }

    public string BuildReasoningStepPrompt(
        string userQuestion,
        string schema,
        AgentExecutionStep step,
        IReadOnlyCollection<AgentStepObservation> priorObservations,
        AgentInvestigationState investigation)
    {
        var observationsJson = System.Text.Json.JsonSerializer.Serialize(priorObservations.Select(x => new
        {
            x.StepId,
            x.Outcome,
            x.Text,
            x.Hypothesis,
            x.Hypotheses,
            x.HypothesisStatus,
            x.Findings,
            x.Evidence,
            x.Assumptions,
            x.Contradictions,
            x.RemainingUnknowns,
            x.NextBestAction,
            x.InformationGain,
            x.ContradictionRisk,
            x.ConfidenceScore
        }));
        var investigationJson = System.Text.Json.JsonSerializer.Serialize(investigation);
        var stepArgsJson = step.Args.HasValue ? step.Args.Value.GetRawText() : "{}";

        return $$$"""
                 You are performing a reasoning-only step for an autonomous AI Data Analyst.
                 This step must improve the investigation without executing SQL.

                 USER QUESTION:
                 {{{userQuestion}}}

                 STEP:
                 {{{step.Title}}} | {{{step.Type}}}
                 Goal: {{{step.Goal}}}
                 Args JSON:
                 {{{stepArgsJson}}}

                 PROJECT SCHEMA:
                 {{{schema}}}

                 INVESTIGATION STATE:
                 {{{investigationJson}}}

                 PRIOR OBSERVATIONS:
                 {{{observationsJson}}}

                 Return strict JSON only:
                 {
                   "outcome": "Success|Insufficient",
                   "text": "short analytical note in the same language as the user question",
                   "hypothesis": "new or active hypothesis, or null",
                   "hypotheses": ["for GenerateHypotheses, return 3-5 candidate hypotheses or analytical paths"],
                   "hypothesisStatus": "Supported|Weakened|Contradicted|Inconclusive|NotApplicable",
                   "findings": ["reasoning finding or analytical framing"],
                   "evidence": ["evidence already known from prior observations, if any"],
                   "assumptions": ["assumptions being adopted"],
                   "contradictions": ["contradictions or risks noticed"],
                   "remainingUnknowns": ["unknowns that still matter"],
                   "nextBestAction": "most useful next analysis step",
                   "retryRecommended": false,
                   "replanRecommended": false,
                   "needsClarification": false,
                   "clarificationQuestion": null,
                   "answerReady": false,
                   "informationGain": 0.0,
                   "confidenceDelta": 0.0,
                   "contradictionRisk": 0.0,
                   "confidenceScore": 0.0
                 }

                 Step behavior:
                 - ClarifyOrAssume: ask one clarification only when ambiguity would materially change the answer; otherwise record explicit assumptions.
                 - DefineMetric: define metric formula, grain, timeframe, filters, and baseline assumptions.
                 - GenerateHypotheses: produce 3-5 candidate hypotheses or analytical paths, prioritized by expected information gain.
                 - For GenerateHypotheses, fill the "hypotheses" array with separate candidate explanations. Do not compress all hypotheses into one paragraph.
                 - For GenerateHypotheses, set nextBestAction to the highest-value hypothesis test.
                 - SynthesizeFindings: set answerReady true only when the evidence is enough for a final analyst brief.
                 - Keep output concise and concrete.
                 - Do not invent data values that were not observed.
                 - No markdown fences or commentary.
                 """;
    }

    public string BuildFinalAnswerPrompt(
        string userQuestion,
        IReadOnlyCollection<AgentStepObservation> observations,
        AgentInvestigationState investigation,
        FinalAnswerPresentationContext presentationContext)
    {
        var observationsJson = System.Text.Json.JsonSerializer.Serialize(observations.Select(x => new
        {
            x.StepId,
            x.Outcome,
            x.Text,
            x.Hypothesis,
            x.Hypotheses,
            x.HypothesisStatus,
            x.Findings,
            x.Evidence,
            x.Assumptions,
            x.Contradictions,
            x.RemainingUnknowns,
            x.NextBestAction,
            x.InformationGain,
            x.ConfidenceDelta,
            x.ContradictionRisk,
            x.ConfidenceScore,
            Data = TableDataCompactor.CompactForAi(x.Data)
        }));
        var investigationJson = System.Text.Json.JsonSerializer.Serialize(investigation);
        var presentationJson = System.Text.Json.JsonSerializer.Serialize(presentationContext);

        // Re-check intent here because final-answer generation is a separate LLM call and must not
        // reintroduce the analytical brief that the planner intentionally skipped for conversation.
        return $$$"""
                 First classify USER QUESTION as analytical or non-analytical.
                 Non-analytical requests include greetings, thanks, casual conversation, and meta questions about the assistant's capabilities that do not ask about project data.
                 For a non-analytical request, answer directly in a short, friendly, conversational style. Do not use analyst-brief labels or sections such as Answer, Evidence, Caveats, Limitations, Confidence, or Recommended next checks. Do not mention missing analytical data. Ignore the analyst brief rules below in this mode.
                 For an analytical request, provide a concise analyst brief grounded only in the validated observations below.
                 If the observations are insufficient, explain why a reliable answer could not be produced.
                 Answer in the same language as USER QUESTION.
                 If USER QUESTION is Russian, answer in Russian.
                 Do not switch to English unless the user asked in English.
                 Keep the final answer compact: answer first, then evidence/caveat only if useful.

                 PRESENTATION CONTEXT:
                 {{{presentationJson}}}

                 INVESTIGATION STATE:
                 {{{investigationJson}}}

                 Structured artifact rule:
                 - If hasVisibleStructuredArtifact is true, the UI already shows the main table/chart.
                 - In that case, do not output markdown tables, pipe tables, CSV-like rows, or a full row-by-row list.
                 - In that case, summarize what was built and mention the calculation method only briefly.
                 - If sales/revenue was calculated from UnitPrice, Quantity, and Discount, say briefly that sales are calculated with discounts.
                 - If chartBuildFailed is true, you MUST explicitly state that the chart/visualization could NOT be built. NEVER claim or imply that a chart, graph, diagram, or visualization was produced when chartBuildFailed is true — describe the data findings in text instead. If hasVisibleFallbackArtifact is true, add that the underlying data is shown in the table.
                 - Only mention that a chart/graph/visualization was built when hasVisibleStructuredArtifact is true and chartBuildFailed is false.
                 - If chartFailureReason is present, summarize the reason briefly without exposing raw stack traces.

                 Analyst brief rules:
                 - Start with the direct answer or the best-supported conclusion.
                 - Mention the strongest evidence, not every intermediate step.
                 - Mention major assumptions, caveats, or contradictions if they affect the conclusion.
                 - If a clarification is required, ask exactly one concise follow-up question.
                 - Do not overstate certainty. Use confidence and uncertainty from observations.
                 - Use this compact structure unless the user asked for a different format:
                   Answer: <direct conclusion>
                   Evidence: <1-3 strongest evidence points>
                   Caveats: <only material assumptions, contradictions, or data limits>
                   Confidence: <low|medium|high with a short reason>
                   Recommended next checks: <only if uncertainty remains>
                 - If the user question is Russian, translate the labels into Russian.
                 - Do not include a "Recommended next checks" section when no useful next check remains.

                 USER QUESTION:
                 {{{userQuestion}}}

                 OBSERVATIONS:
                 {{{observationsJson}}}
                 """;
    }
}

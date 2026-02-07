# Test Scenarios: Thinking Analyst Chat System

## Scenario 1: Ambiguous Question → System Asks for Clarification

**Input**: User sends "покажи продажи"

**Expected behavior**:
1. IntentAnalyzer returns: `confidence: 0.5`, `ambiguities: ["За какой период?", "По каким товарам/категориям?", "В каком разрезе (по дням, месяцам)?"]`
2. `intent.NeedsClarification` → true
3. System sends Text MessagePart: "Мне нужно уточнить несколько моментов:\n• За какой период?\n• По каким товарам/категориям?\n• В каком разрезе (по дням, месяцам)?"
4. `botMessage.Status = Success`
5. No SQL executed
6. No AI orchestration plan generated

**Assertions**:
- No MessageStep records created
- One MessagePart (type=Text) with clarification questions
- botMessage.Answer contains clarification text

---

## Scenario 2: Database Not Found → Pre-flight Blocker

**Input**: Chat has `DatabaseId = null`

**Expected behavior**:
1. `GetChatContextAsync()` throws "У чата не указана база данных"
2. `botMessage.Status = Failed`
3. Error message shown to user

**Assertions**:
- botMessage.Status = Failed
- botMessage.ErrorMessage contains "база данных"

---

## Scenario 3: Empty Schema → Pre-flight Blocker

**Input**: Valid database, but no tables synced

**Expected behavior**:
1. IntentAnalyzer runs (returns data_query)
2. PreflightChecker: schema description too short → blocker
3. System sends: "Не могу выполнить запрос:\n• Схема базы данных пуста. Необходимо сначала синхронизировать схему."
4. `botMessage.Status = Failed`

**Assertions**:
- No orchestration plan generated
- No SQL executed
- Clear error message to user

---

## Scenario 4: SQL Error → Step Fails, Others Continue

**Input**: "Покажи общую выручку и топ-5 товаров" (results in 2 ExecuteSql steps)

**Expected behavior**:
1. Intent analysis → `type: "data_query"`
2. Pre-flight passes
3. AI generates plan: `[ExecuteSql(s1: "SELECT SUM(total)..."), ExecuteSql(s2: "SELECT name, SUM(total)... FROM nonexistent_table"), Summarize(s3)]`
4. Step s1 executes successfully → Table part emitted
5. Step s2 fails (PostgreSQL error) → Error part emitted, added to failedStepIds
6. Step s3 depends on s1 and s2. Since s2 is in "use" array and failed, s3 is skipped (or partially executes with available data)
7. `botMessage.Status = Success` (partial success — s1 worked)

**Assertions**:
- MessageStep s1: Status=Success
- MessageStep s2: Status=Failed, Error contains SQL error
- botMessage.Status = Success (not Failed)
- User sees both the successful table AND an error message

---

## Scenario 5: Edge Case — NULL Values Detected

**Input**: "Средняя зарплата по отделам" on a table with NULL salaries

**Expected behavior**:
1. Intent: `type: "aggregation"`, `metric: "зарплата"`, `groupBy: "отдел"`
2. Pre-flight: edge case `NULL_VALUES` predicted
3. SQL executes, returns data with NULL values
4. StepExecutor post-check detects NULLs in results
5. Note emitted: "ℹ Результат содержит NULL-значения, что может влиять на агрегаты."
6. Data shown normally + note

**Assertions**:
- MessagePart with notes text exists
- Table data still shown correctly
- Note appears after table

---

## Scenario 6: Empty Result Set

**Input**: "Покажи заказы за 2030 год" (no data exists)

**Expected behavior**:
1. Intent: `type: "data_query"`, `timePeriod: "2030"`
2. SQL executes, returns 0 rows
3. StepExecutor note: "ℹ Запрос вернул 0 строк. Возможно, данные отсутствуют для указанных условий."
4. Empty table shown + note

**Assertions**:
- Table part with rowCount=0
- Notes text part present

---

## Scenario 7: Plan Validation Failure

**Input**: AI returns malformed JSON

**Expected behavior**:
1. Intent and pre-flight pass
2. AI returns: `{"invalid": "json"}`
3. `ParseAndValidatePlan()` returns: `ValidationErrors: ["AI response missing 'steps' array"]`
4. Exception thrown: "Plan validation failed: AI response missing 'steps' array"
5. `botMessage.Status = Failed`

**Assertions**:
- botMessage.Status = Failed
- botMessage.ErrorMessage contains "Plan validation failed"
- No steps executed

---

## Scenario 8: Too Many Steps

**Input**: AI returns plan with 25 steps

**Expected behavior**:
1. `ParseAndValidatePlan()`: `ValidationErrors: ["Plan has 25 steps, max is 20"]`
2. `plan.IsValid` → false
3. Exception thrown
4. `botMessage.Status = Failed`

---

## Scenario 9: General Question (No SQL)

**Input**: "Привет! Как дела?"

**Expected behavior**:
1. IntentAnalyzer: `type: "general_question"`, `confidence: 0.95`
2. Pre-flight: suggestion "Этот вопрос не требует SQL-запроса."
3. AI plan: `[Answer(s1: "Привет! Я готов помочь с анализом данных...")]`
4. Answer step executed inline (no AI call)
5. Text response shown

**Assertions**:
- No ExecuteSql steps
- One Text MessagePart
- botMessage.Status = Success

---

## Scenario 10: Context Persistence Across Messages

**Input**: Message 1: "Покажи выручку за Q1 2024", Message 2: "А за Q2?"

**Expected behavior**:
1. Message 1:
   - Intent: `metric: "выручка"`, `timePeriod: "Q1 2024"`
   - SQL executed successfully
   - Context updated: `CurrentTopic: "выручка"`, `LastSuccessfulSql: "SELECT..."`, `ActiveFiltersJson: {"timePeriod":"Q1 2024"}`
2. Message 2:
   - IntentAnalyzer receives context summary mentioning "выручка за Q1"
   - AI understands "Q2" refers to same metric with different period
   - Plan correctly modifies time period

**Assertions**:
- StructuredChatContext updated after message 1
- Message 2's AI prompt includes context from message 1
- LastSuccessfulSql populated

---

## Scenario 11: Dependency Chain Skip

**Input**: Plan: `[ExecuteSql(s1), BuildChart(s2, source=s1), Explain(s3, source=s1)]`

If s1 fails:
1. s2 depends on s1 → skipped: "Шаг s2 (BuildChart) пропущен: зависимый шаг не выполнен."
2. s3 depends on s1 → skipped: "Шаг s3 (Explain) пропущен: зависимый шаг не выполнен."
3. botMessage.Status = Failed (all steps failed/skipped)

**Assertions**:
- PlannedStep s2: Skipped=true, SkipReason set
- PlannedStep s3: Skipped=true, SkipReason set
- Two Text MessageParts with skip messages
- botMessage.Status = Failed

---

## Scenario 12: Suggestions Generation

**Input**: "Сколько пользователей зарегистрировалось за последний месяц?"

**Expected behavior**:
1. Successful SQL + Explain
2. Context update generates suggestions: `["Какой тренд регистраций за последние 6 месяцев?", "Из каких источников приходят пользователи?", "Какой процент активных пользователей?"]`
3. Text MessagePart with suggestions shown

**Assertions**:
- StructuredChatContext.SuggestionsJson contains JSON array
- MessagePart with text containing "Возможные следующие вопросы"

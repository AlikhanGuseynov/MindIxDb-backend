# Текущая архитектура чат-системы

## 1. Общий Flow (последовательность шагов)

```
Клиент (браузер)
    │
    ▼
[SignalR WebSocket] ── /hubs/chat
    │
    ▼
ChatHub.SendMessage(hashChatId, text)          ← src/Api/Hubs/ChatHub.cs:35
    │  decode hashId → chatId
    │  parse userId from JWT
    ▼
ChatMessageProcessor.HandleUserMessageAsync()  ← src/Application/Services/ChatMessageProcessor.cs:49
    │
    ├─ 1. SaveUserMessageAsync()               ← :75
    │     └─ Message(Status=Success) → DB → SignalR "newMessage"
    │
    ├─ 2. GenerateBotReplyAsync()              ← :92
    │     │
    │     ├─ 2a. Создать bot Message(Status=Answering) → DB → SignalR "newMessage"
    │     │
    │     ├─ 2b. Получить контекст чата (projectId, databaseId)   ← :111
    │     │
    │     ├─ 2c. Построить промпт:
    │     │     ├─ BuildIntro()                     ← PromptBuilder.cs:13
    │     │     ├─ BuildSchemaDescription()          ← PromptBuilder.cs:65
    │     │     ├─ EnsureUpToDateAsync() (summary)   ← ChatSummaryService.cs:45
    │     │     └─ BuildOrchestrationPrompt()        ← PromptBuilder.cs:72
    │     │
    │     ├─ 2d. AI.GenerateAnswerAsync(prompt)  → JSON с шагами
    │     │
    │     ├─ 2e. Парсинг JSON: извлечь массив steps[]
    │     │
    │     └─ 2f. Последовательное выполнение шагов:
    │           │
    │           │  Для каждого step:
    │           ├─ SignalR "updateStatus" (running)
    │           ├─ PersistStepStart → DB → SignalR "stepStarted"
    │           ├─ handler.HandleAsync(step, ctx)
    │           ├─ PersistStepFinish → DB
    │           ├─ EmitResultAsMessagePart → DB → SignalR "messagePartAdded"
    │           └─ SignalR "stepCompleted"
    │
    ├─ 3. Сформировать botMessage.Answer (Summarize > последний Text > "Готово.")
    │
    ├─ 4. botMessage.Status = Success (или Failed при ошибке)
    │
    └─ 5. UpdateMessage() → DB → SignalR "updateMessage"
```

### Временная диаграмма вызовов AI

```
HandleUserMessageAsync
    │
    ├── [AI CALL #1] ChatSummaryService.EnsureUpToDateAsync  ← обновление резюме
    │       └── GPT-4.1 Mini: "Обнови контекст диалога..."
    │
    ├── [AI CALL #2] GenerateAnswerAsync(orchestration prompt)  ← план шагов
    │       └── GPT-4.1 Mini: "Сформируй JSON со steps[]..."
    │
    └── [AI CALLS #3..N] Внутри хендлеров (ExplainHandler, SummarizeHandler, AnswerHandler)
            └── GPT-4.1 Mini: объяснения, резюме, ответы
```

**Минимум AI-вызовов**: 2 (summary + orchestration, если план содержит только ExecuteSql)
**Максимум AI-вызовов**: 2 + количество Explain/Summarize/Answer шагов в плане

---

## 2. Компоненты системы

| Компонент | Файл | Строк | Ответственность |
|-----------|------|-------|-----------------|
| **ChatHub** | `src/Api/Hubs/ChatHub.cs` | 41 | SignalR входная точка, decode hashId, маршрутизация |
| **ChatMessageProcessor** | `src/Application/Services/ChatMessageProcessor.cs` | 656 | Оркестрация полного цикла обработки сообщения |
| **PromptBuilder** | `src/Application/Services/PromptBuilder.cs` | 142 | Формирование промптов для AI |
| **ChatSummaryService** | `src/Application/Services/ChatSummaryService.cs` | 127 | Управление контекстом/памятью диалога |
| **ExecuteSqlHandler** | `src/Application/Actions/ExecuteSqlHandler.cs` | 25 | Валидация и выполнение SQL |
| **BuildChartHandler** | `src/Application/Actions/BuildChartHandler.cs` | 153 | Генерация ECharts спецификаций |
| **ExplainHandler** | `src/Application/Actions/ExplainHandler.cs` | 29 | AI-объяснение результатов |
| **SummarizeHandler** | `src/Application/Actions/SummarizeHandler.cs` | 35 | AI-резюмирование шагов |
| **AnswerHandler** | `src/Application/Actions/AnswerHandler.cs` | 29 | AI-ответ на вопрос |
| **SqlGuard** | `src/Shared/Utils/SqlGuard.cs` | 27 | Валидация SQL безопасности |
| **TableDataCompactor** | `src/Application/Utils/TableDataCompactor.cs` | 124 | Компактификация данных для AI |
| **AiProviderFactory** | `src/Infrastructure/AI/AiProviderFactory.cs` | 15 | Фабрика AI-провайдеров |
| **OpenAiProvider** | `src/Infrastructure/AI/OpenAiProvider.cs` | 114 | Интеграция с OpenAI API |
| **PostgresExecutor** | `src/Infrastructure/SqlEngines/PostgresExecutor.cs` | 90 | Выполнение SQL на PostgreSQL |

### Диаграмма зависимостей

```
ChatHub
  └── IChatMessageProcessor
        ├── AppDbContext
        ├── IHubContext<ChatHub>
        ├── IAiProviderFactory
        │     └── IAiProvider (OpenAI / Gemini / DeepSeek)
        ├── IPromptBuilder
        │     └── ISchemaRevisionService
        ├── IChatSummaryService
        │     └── IAiProviderFactory
        ├── ISqlExecutor
        │     └── AppDbContext (для credentials внешней БД)
        ├── IEnumerable<IActionHandler>
        │     ├── ExecuteSqlHandler → ISqlExecutor, SqlGuard
        │     ├── BuildChartHandler (без внешних зависимостей)
        │     ├── ExplainHandler → IAiProviderFactory
        │     ├── SummarizeHandler → IAiProviderFactory
        │     └── AnswerHandler → IAiProviderFactory
        └── LangfuseTracing
```

---

## 3. Формирование контекста

Контекст для AI формируется в `GenerateBotReplyAsync()` (ChatMessageProcessor.cs:108-126) из 4 компонентов:

### 3.1 Intro (системная роль)

```csharp
// PromptBuilder.cs:13-17
public string BuildIntro()
{
    return """
    Ты — эксперт по базам данных и бизнес аналитик со стажем 10 лет,
    специализируешься на генерации корректных SQL-запросов по запросу пользователя.
    """;
}
```

**Замечание**: Intro статичен и не учитывает тип БД (PostgreSQL/MySQL/MSSQL).

### 3.2 Схема БД

```csharp
// PromptBuilder.cs:65-70
public async Task<string> BuildSchemaDescription(long projectId, long databaseId, Guid userId)
{
    var schema = await _schemaRevisionService.GetSchemaForPromptAsync(projectId, databaseId, userId);
    return BuildSchemaDescriptionFromTable(schema);
}
```

Формат вывода схемы (PromptBuilder.cs:20-62):
```
Схема базы:

orders (Заказы): Таблица заказов клиентов
  - id (Идентификатор) [PK, bigint]
  - customer_id (Клиент) [FK, bigint]: Ссылка на клиента
  - total [numeric]
  - created_at [timestamp]
```

Колонки сортируются: PK первыми, затем FK, затем по имени.

### 3.3 Резюме чата (ChatSummary)

```csharp
// ChatMessageProcessor.cs:117-119
var summaryWindow = _config.GetValue("Chat:SummaryRecentWindow", 12);
var chatSummary = await _chatSummaryService.EnsureUpToDateAsync(
    userMessage.ChatId, summaryWindow, CancellationToken.None);
```

Процесс обновления (ChatSummaryService.cs:45-126):
1. Загружает существующий `ChatSummary` из БД
2. Проверяет `Chat:SummaryEnabled` (default: true)
3. Загружает сообщения с момента `UpToMessageCreatedAtUtc`
4. Фильтрует: user-сообщения с Question + bot-сообщения с Answer и Status=Success
5. Берет последние `recentWindow` (default: 12) сообщений
6. Отправляет AI запрос на обновление резюме
7. Ограничивает результат `Chat:SummaryMaxChars` (default: 900) символами
8. Сохраняет обновленный `ChatSummary` в БД

### 3.4 Правила (rules)

```csharp
// ChatMessageProcessor.cs:116
var rules = "Только SELECT; всегда LIMIT; JSON строго по схеме;";
```

**Замечание**: Правила захардкожены строкой, не конфигурируемы.

### 3.5 Итоговый промпт

Все компоненты объединяются в `BuildOrchestrationPrompt()` (PromptBuilder.cs:72-141):

```
{intro}

-- RULES --
{rules}

-- PROJECT SCHEMA --
{schema}

-- DIALOG CONTEXT --  (если есть summary)
{chatSummaryText}

СФОРМИРУЙ СТРОГИЙ JSON БЕЗ ТЕКСТА ВНЕ JSON ПО СХЕМЕ.
[описание доступных типов шагов и JSON-формат]

ТРЕБОВАНИЯ:
- Только SELECT, никаких DML/DDL.
- Всегда добавляй LIMIT.
- ...

ВОПРОС ПОЛЬЗОВАТЕЛЯ:
{userQuestion}
```

---

## 4. Генерация SQL

### 4.1 AI генерирует план

AI получает промпт и возвращает JSON:
```json
{
  "version": "1.0",
  "steps": [
    { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT ...", "rowLimit": 200 } },
    { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } }
  ]
}
```

**Парсинг** (ChatMessageProcessor.cs:131-152):
```csharp
using var doc = JsonDocument.Parse(raw);

if (!doc.RootElement.TryGetProperty("steps", out var stepsEl) ||
    stepsEl.ValueKind != JsonValueKind.Array)
{
    throw new Exception("AI orchestration JSON missing 'steps' array.");
}

var steps = stepsEl.EnumerateArray()
    .Select(e => new Step(
        e.GetProperty("id").GetString()!,
        e.GetProperty("type").GetString()!,
        e.GetProperty("args")
    ))
    .ToList();
```

### 4.2 Валидация SQL (SqlGuard)

```csharp
// SqlGuard.cs:14-26
public static string EnsureSelectWithLimit(string sql, int limit)
```

Проверки:
1. SQL не пустой
2. Начинается с `SELECT` или `WITH` (regex)
3. Не содержит запрещенных операторов: `UPDATE`, `DELETE`, `INSERT`, `ALTER`, `DROP`, `TRUNCATE`, `MERGE`, `COPY`
4. Не содержит нескольких выражений (проверка на `;`)
5. Если нет `LIMIT` — автоматически добавляется `LIMIT {rowLimit}`

### 4.3 Выполнение SQL

```csharp
// ExecuteSqlHandler.cs:15-24
public async Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct)
{
    var sql = step.Args.GetProperty("sql").GetString()!;
    var rowLimit = step.Args.TryGetProperty("rowLimit", out var rl)
        ? rl.GetInt32() : ctx.DefaultRowLimit;  // default: 200
    var safeSql = SqlGuard.EnsureSelectWithLimit(sql, rowLimit);
    var data = await _executor.ExecuteAsync(ctx.DatabaseId, safeSql);
    return new StepResult(step.Id, Type, Data: data);
}
```

PostgresExecutor (PostgresExecutor.cs:17-51):
1. Загружает credentials из `Databases` таблицы
2. Декодирует base64-пароль
3. Открывает NpgsqlConnection
4. Выполняет SQL через `NpgsqlCommand`
5. Загружает результат в `DataTable`
6. Сериализует в JSON: `{ columns, rows, rowCount, truncated }`

**Формат результата**:
```json
{
  "columns": [{ "name": "id", "type": "Int64" }, { "name": "name", "type": "String" }],
  "rows": [[1, "Alice"], [2, "Bob"]],
  "rowCount": 2,
  "truncated": false
}
```

---

## 5. Выполнение запросов

### 5.1 Модель оркестрации

Шаги выполняются **последовательно** в `foreach` (ChatMessageProcessor.cs:154-244).

`OrchestrationContext` хранит результаты всех шагов:
```csharp
// StepModels.cs:9-16
public sealed class OrchestrationContext
{
    public long ProjectId { get; init; }
    public long DatabaseId { get; init; }
    public Guid UserId { get; init; }
    public int DefaultRowLimit { get; init; } = 200;
    public Dictionary<string, StepResult> Results { get; } = new();
}
```

Каждый шаг может ссылаться на предыдущие через `sourceStepId` или `use[]`.

### 5.2 Маршрутизация по типу шага

```
step.Type → IActionHandler (через DI)
─────────────────────────────────────
"ExecuteSql"  → ExecuteSqlHandler   (SQL → данные)
"BuildChart"  → BuildChartHandler   (данные → ECharts spec)
"Explain"     → ExplainHandler      (данные → AI текст)
"Summarize"   → SummarizeHandler    (шаги → AI финальный ответ)
"Answer"      → ОСОБЫЙ СЛУЧАЙ*     (текст из args напрямую)
```

**\* Answer-step** обрабатывается напрямую в `ChatMessageProcessor` (строки 161-197), минуя `AnswerHandler`. Текст извлекается из `args.text` или `args.question` через `ExtractAnswerText()`.

**Замечание**: `AnswerHandler` класс существует (Actions/AnswerHandler.cs), но НЕ используется — его обходит inline-логика в ChatMessageProcessor.

### 5.3 Превращение результатов в MessagePart

`EmitResultAsMessagePartAsync()` (ChatMessageProcessor.cs:306-401) преобразует результаты:

| StepResult.Type | MessagePart.Type | Payload |
|-----------------|-----------------|---------|
| ExecuteSql | Table | `{ stepId, title, columns, tableRef: { resultId, preview, previewLimit, rowCount, truncated } }` |
| BuildChart | Chart | `{ stepId, title, spec: ECharts }` |
| Любой текстовый | Text | `{ stepId, text }` |

Для ExecuteSql дополнительно создается `TableResult` в БД с полными данными (ChatMessageProcessor.cs:453-467), а в MessagePart сохраняется preview (первые 30 строк).

### 5.4 SignalR-события (хронология)

```
1. "newMessage"       ← user message создан
2. "newMessage"       ← bot message создан (Status=Answering)
3. "updateStatus"     ← running:ExecuteSql
4. "stepStarted"      ← step s1 started
5. "messagePartAdded" ← Table part
6. "stepCompleted"    ← step s1 Success
7. "updateStatus"     ← running:Explain
8. "stepStarted"      ← step s2 started
9. "messagePartAdded" ← Text part
10. "stepCompleted"   ← step s2 Success
11. "updateMessage"   ← final bot message (Status=Success)
```

---

## 6. Обработка ошибок

### 6.1 Уровень оркестрации (ChatMessageProcessor.cs)

**Ошибка парсинга JSON от AI** (строка 131-137):
```csharp
using var doc = JsonDocument.Parse(raw);
if (!doc.RootElement.TryGetProperty("steps", out var stepsEl) ||
    stepsEl.ValueKind != JsonValueKind.Array)
{
    throw new Exception("AI orchestration JSON missing 'steps' array.");
}
```
→ Ловится внешним catch → `botMessage.Status = Failed`, `botMessage.ErrorMessage = ex.Message`

**Ошибка в шаге** (строки 231-243):
```csharp
catch (Exception ex)
{
    await PersistStepFinishAsync(persistedStep, "Failed", null, ex.Message);
    await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Error",
        JsonSerializer.Serialize(new { stepId = step.Id, message = ex.Message }));
    throw;  // ← rethrow прекращает выполнение ВСЕХ последующих шагов
}
```

**Внешний catch** (строки 256-260):
```csharp
catch (Exception ex)
{
    botMessage.Status = MessageStatus.Failed;
    botMessage.ErrorMessage = ex.Message;
}
```

### 6.2 Уровень SQL (SqlGuard)

| Ошибка | Исключение | Строка |
|--------|-----------|--------|
| Пустой SQL | `ArgumentException("SQL is empty")` | SqlGuard.cs:16 |
| Не SELECT | `InvalidOperationException("Только SELECT разрешён")` | SqlGuard.cs:17 |
| Запрещённый оператор | `InvalidOperationException("Запрещённый оператор в SQL")` | SqlGuard.cs:18 |
| Несколько выражений | `InvalidOperationException("Несколько выражений запрещено")` | SqlGuard.cs:19 |

### 6.3 Уровень выполнения SQL (PostgresExecutor)

```csharp
// PostgresExecutor.cs:29-51
try { /* execute SQL */ }
catch (Exception ex)
{
    return JsonSerializer.Serialize(new
    {
        error = "Ошибка при выполнении SQL-запроса",
        detail = ex.Message
    });
}
```

**КРИТИЧЕСКОЕ ЗАМЕЧАНИЕ**: PostgresExecutor НЕ бросает исключение при ошибке SQL — он возвращает JSON с ошибкой как строку. Это значит:
- `ExecuteSqlHandler` получит "успешный" `StepResult` с `Data` содержащим `{ error, detail }`
- `EmitResultAsMessagePartAsync` попытается отобразить это как Table
- Ошибка SQL не приведет к пометке шага как Failed

### 6.4 Уровень AI-провайдеров

```csharp
// OpenAiProvider.cs:65
response.EnsureSuccessStatusCode();  // → HttpRequestException при HTTP ошибках
```

Нет retry-логики, timeout-ов, rate limit handling.

### 6.5 Обзор каскада ошибок

```
Ошибка AI (HTTP)
    └─► catch в GenerateBotReplyAsync → Status=Failed, ErrorMessage

Ошибка парсинга JSON
    └─► catch в GenerateBotReplyAsync → Status=Failed, ErrorMessage

Ошибка SqlGuard
    └─► catch в step loop → PersistStepFinish(Failed) → Error MessagePart → rethrow
        └─► catch в GenerateBotReplyAsync → Status=Failed

Ошибка SQL execution
    └─► НЕ ловится (возвращается как JSON-строка с error) → показывается как "Table"

Ошибка в BuildChart/Explain/Summarize
    └─► catch в step loop → PersistStepFinish(Failed) → Error MessagePart → rethrow
        └─► catch в GenerateBotReplyAsync → Status=Failed
```

---

## 7. Система памяти

### 7.1 Модель данных

```csharp
// ChatSummary.cs
public class ChatSummary
{
    public long ChatId { get; set; }           // PK, FK → Chat
    public string SummaryText { get; set; }     // текст резюме
    public DateTime? UpToMessageCreatedAtUtc { get; set; }  // водяной знак
    public DateTime UpdatedAtUtc { get; set; }
}
```

Связь: один Chat → один ChatSummary (1:1).

### 7.2 Конфигурация

| Параметр | Default | Описание |
|----------|---------|----------|
| `Chat:SummaryEnabled` | `true` | Включить/выключить систему резюме |
| `Chat:SummaryRecentWindow` | `12` | Макс. кол-во последних сообщений для резюме |
| `Chat:SummaryMaxChars` | `900` | Максимальная длина текста резюме |

### 7.3 Алгоритм обновления

```
EnsureUpToDateAsync(chatId, recentWindow=12)
    │
    ├── 1. Загрузить ChatSummary (или создать пустой)
    │
    ├── 2. Проверить Chat:SummaryEnabled → если false, вернуть текущий текст
    │
    ├── 3. Загрузить сообщения с CreatedAt > UpToMessageCreatedAtUtc
    │      Фильтр:
    │      - User: Question не пустой
    │      - Bot: Answer не пустой + Status = Success
    │
    ├── 4. Если нет новых сообщений → вернуть текущий текст
    │
    ├── 5. Если сообщений > recentWindow → взять последние recentWindow
    │
    ├── 6. Сформировать промпт:
    │      "Обнови контекст одним абзацем. Макс {maxChars} символов."
    │      + текущий контекст + новые сообщения
    │
    ├── 7. AI → обновлённый текст
    │
    ├── 8. Обрезать до maxChars если нужно
    │
    └── 9. Сохранить: SummaryText, UpToMessageCreatedAtUtc = last.CreatedAt
```

### 7.4 Что сохраняется, а что нет

**Сохраняется в summary**:
- Вопросы пользователя (Question)
- Ответы бота (Answer) — только успешные

**НЕ сохраняется в summary**:
- SQL-запросы, которые выполнялись
- Данные таблиц (результаты ExecuteSql)
- Графики и их спецификации
- Ошибки (Failed сообщения фильтруются)
- Промежуточные шаги (Steps)
- `AiAnswer` (сырой JSON от AI)

### 7.5 Потенциальные проблемы

1. **Резюме обновляется ПЕРЕД ответом на текущий вопрос** — текущий вопрос пользователя НЕ включается в summary, т.к. bot message ещё не создан с Answer
2. **Окно в 12 сообщений может быть мало** для длинных диалогов
3. **Нет хранения конкретных SQL/данных** — AI теряет знание о том, какие запросы уже выполнялись
4. **Race condition**: если два сообщения обрабатываются одновременно, могут конкурировать за обновление ChatSummary

---

## 8. Точки принятия решений

### 8.1 Выбор AI-модели

```csharp
// ChatMessageProcessor.cs:110 — ЗАХАРДКОЖЕНО
var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);

// ChatSummaryService.cs:109 — ЗАХАРДКОЖЕНО
var provider = _aiFactory.GetProvider(AiModel.Gpt41Mini);

// ExplainHandler.cs:21, SummarizeHandler.cs:23, AnswerHandler.cs:24 — ЗАХАРДКОЖЕНО
var provider = _ai.GetProvider(AiModel.Gpt41Mini);
```

**Везде используется GPT-4.1 Mini**. Нет логики выбора модели в зависимости от сложности запроса.

### 8.2 Маршрутизация Answer-шага

```csharp
// ChatMessageProcessor.cs:161-197
if (string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase))
{
    // Inline обработка — текст берётся напрямую из args
    var answerText = ExtractAnswerText(step.Args);
    // ...
    continue;  // ← пропускает handler lookup
}

// Для всех остальных типов:
var handler = _handlers.FirstOrDefault(h =>
    string.Equals(h.Type, step.Type, StringComparison.OrdinalIgnoreCase))
    ?? throw new Exception($"No handler for type {step.Type}");
```

**Решение**: Answer-тип — это "готовый текст от AI", не нужно повторно вызывать AI.

### 8.3 Формирование итогового ответа

```csharp
// ChatMessageProcessor.cs:250-254
botMessage.Answer =
    ctx.Results.Values
        .LastOrDefault(r => string.Equals(r.Type, "Summarize", ...))?.Text
    ?? ctx.Results.Values.LastOrDefault(r => !string.IsNullOrWhiteSpace(r.Text))?.Text
    ?? "Готово.";
```

**Приоритет**:
1. Последний Summarize-шаг
2. Последний шаг с непустым Text (включая Answer, Explain)
3. Fallback: "Готово."

### 8.4 Определение нужен ли LIMIT

```csharp
// ExecuteSqlHandler.cs:18
var rowLimit = step.Args.TryGetProperty("rowLimit", out var rl)
    ? rl.GetInt32()
    : ctx.DefaultRowLimit;  // 200
```

**AI решает** rowLimit через args. Если не указан — 200.

### 8.5 Проверка chat context

```csharp
// ChatMessageProcessor.cs:644-655
private async Task<(long ProjectId, long DatabaseId)> GetChatContextAsync(long chatId)
{
    var chat = await _db.Chats.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chatId)
        ?? throw new Exception("Чат не найден");
    if (chat.DatabaseId == null)
        throw new Exception("У чата не указана база данных");
    return (chat.ProjectId, chat.DatabaseId.Value);
}
```

---

## 9. Текущие ограничения

### 9.1 Отсутствие retry и восстановления

- **Нет retry для AI-вызовов**: HTTP ошибки, таймауты, rate limits приводят к немедленному Failed
- **Нет retry для SQL**: ошибки подключения к внешней БД не повторяются
- **Один Failed шаг = весь ответ Failed**: `throw` в catch-блоке шага прерывает цикл (строка 242)

### 9.2 Отсутствие валидации AI-ответа

- **Нет проверки формата JSON** перед парсингом (только try/catch)
- **Нет проверки типов шагов**: AI может вернуть неизвестный тип → `No handler for type X`
- **Нет проверки зависимостей**: AI может указать `sourceStepId: "s5"` для шага s2, хотя s5 ещё не выполнен
- **Нет проверки количества шагов**: AI может вернуть 0 шагов или 100 шагов
- **Нет проверки дублирования step.Id**

### 9.3 Проблемы с ошибками SQL

PostgresExecutor возвращает ошибку как JSON-строку (не бросает exception):
```csharp
return JsonSerializer.Serialize(new { error = "...", detail = ex.Message });
```

Это приводит к тому, что:
- `ExecuteSqlHandler` считает запрос "успешным"
- `EmitResultAsMessagePartAsync` пытается отобразить ошибку как Table
- Пользователь может увидеть некорректный Table вместо ошибки

### 9.4 Безопасность SQL

**SqlGuard ограничения**:
- Regex-проверка `SelectOnly` не учитывает комментарии: `/* */ UPDATE...` может пройти
- Нет проверки подзапросов с side effects (user-defined functions)
- Нет проверки на `COPY TO`, `pg_read_file`, `lo_export` и другие PostgreSQL-специфичные функции
- Нет проверки длины SQL (можно отправить огромный запрос)
- LIMIT инъекция примитивная — не учитывает подзапросы, UNION

### 9.5 Отсутствие ограничений

- **Нет таймаута на SQL-запросы к внешней БД** — долгий запрос блокирует обработку
- **Нет таймаута на AI-вызовы** — HttpClient timeout по умолчанию (100 секунд)
- **Нет ограничения на количество шагов** — AI может вернуть много шагов
- **Нет ограничения на размер данных** от ExecuteSql — большая таблица загружается целиком
- **Нет CancellationToken** в ряде мест (или передаётся `CancellationToken.None`)

### 9.6 Конкурентность

- Нет защиты от параллельной обработки сообщений в одном чате
- `ChatSummary` может обновляться одновременно из двух обработчиков
- `GetNextPartOrderAsync` может вернуть одинаковый order для параллельных вызовов

### 9.7 Отсутствие контекста в промпте

- **Нет истории последних сообщений** в промпте — только компрессированный summary
- **Нет информации о типе БД** (PostgreSQL/MySQL/MSSQL) в промпте
- **Нет информации о предыдущих SQL-запросах** — AI не знает какие запросы уже выполнялись
- **Нет пользовательских предпочтений** (язык ответа, уровень детализации)

---

## 10. Возможности для улучшения

### 10.1 Pre-flight checks (до вызова AI)

**Место**: `GenerateBotReplyAsync()`, перед строкой 128

```
Потенциальные проверки:
├── Валидация длины вопроса (min/max)
├── Проверка что chat.DatabaseId существует и БД доступна
├── Проверка что схема не пустая (есть таблицы)
├── Rate limiting (кол-во сообщений в минуту)
├── Проверка что нет уже обрабатываемого сообщения для этого чата
└── Фильтрация/санитизация user input
```

### 10.2 Валидация AI-ответа (после вызова AI)

**Место**: между строками 130 и 139 в ChatMessageProcessor.cs

```
Потенциальные проверки:
├── Валидация JSON-схемы ответа (JSON Schema)
├── Проверка что все step.Type известны
├── Проверка что sourceStepId ссылается на предыдущий шаг
├── Ограничение количества шагов (max 10?)
├── Проверка уникальности step.Id
├── Retry при невалидном JSON (попросить AI исправить)
└── Fallback: если JSON невалиден, попробовать Answer-only
```

### 10.3 Улучшение SQL-обработки

**Место**: `ExecuteSqlHandler.HandleAsync()` и `PostgresExecutor.ExecuteAsync()`

```
Улучшения:
├── PostgresExecutor: бросать exception при SQL-ошибке (не возвращать JSON)
├── Добавить command timeout (CommandTimeout = 30)
├── Добавить проверку размера результата перед сериализацией
├── Retry при transient SQL errors (connection reset, timeout)
├── Логирование SQL-запросов (без данных) для отладки
└── SqlGuard: расширить проверки (комментарии, подзапросы, pg_* функции)
```

### 10.4 Контекст и промпт

**Место**: `PromptBuilder.BuildOrchestrationPrompt()`

```
Улучшения:
├── Добавить тип БД (PostgreSQL/MySQL) в промпт для диалект-специфичного SQL
├── Добавить последние N сообщений (не только summary) для точности
├── Добавить информацию о предыдущих успешных SQL в этом чате
├── Добавить sample data (первые 3 строки каждой таблицы)
├── Динамический intro в зависимости от контекста
└── Добавить few-shot примеры для конкретного типа БД
```

### 10.5 Обработка ошибок и восстановление

**Место**: цикл шагов (строки 154-244)

```
Улучшения:
├── Не прерывать весь цикл при ошибке одного шага
│   (пропускать зависимые шаги, продолжать независимые)
├── Retry для AI-вызовов (ExplainHandler, SummarizeHandler)
│   с exponential backoff
├── Fallback стратегия: если ExecuteSql failed → попросить AI
│   переформулировать SQL
├── Partial success: если 3 из 4 шагов прошли, показать частичный ответ
├── Timeout для каждого шага (не только общий)
└── Circuit breaker для AI-провайдеров
```

### 10.6 Edge case detection

**Место**: различные точки в flow

```
Кейсы для обработки:
├── Пустая схема БД → информативное сообщение вместо генерации SQL
├── Вопрос не связан с данными (приветствие, meta-вопрос) → Answer-only без SQL
├── Слишком большой результат SQL (>10k строк) → предупреждение + pagination
├── AI вернул SQL с синтаксической ошибкой → retry с текстом ошибки
├── БД недоступна → кэшированный ответ или информативная ошибка
├── Дублирующийся вопрос → кэш предыдущего ответа
└── Concurrent messages в одном чате → очередь или блокировка
```

### 10.7 Observability и мониторинг

**Текущее**: LangfuseTracing для AI-вызовов

```
Улучшения:
├── Метрики: время каждого шага, общее время ответа
├── Метрики: процент Failed сообщений по чатам/проектам
├── Логирование SQL-запросов (без user data) для аудита
├── Алерты: если >X% ответов Failed
├── Dashboard: использование AI-токенов по проектам
└── Трейсинг: полный trace от SignalR до ответа
```

### 10.8 Конкретные изменения в коде

| Файл:строка | Что изменить | Приоритет |
|-------------|-------------|-----------|
| `PostgresExecutor.cs:43-51` | Бросать exception вместо JSON с ошибкой | Высокий |
| `ChatMessageProcessor.cs:110` | Сделать модель конфигурируемой | Средний |
| `ChatMessageProcessor.cs:116` | Вынести rules в конфигурацию | Низкий |
| `ChatMessageProcessor.cs:131` | Добавить JSON-валидацию + retry | Высокий |
| `ChatMessageProcessor.cs:242` | Не прерывать цикл, partial success | Средний |
| `PromptBuilder.cs:72` | Добавить тип БД в промпт | Средний |
| `SqlGuard.cs:7` | Расширить regex для комментариев | Средний |
| `PostgresExecutor.cs:34` | Добавить `cmd.CommandTimeout` | Высокий |
| `ChatSummaryService.cs:70` | Добавить SQL/данные в context | Средний |
| `OpenAiProvider.cs:60` | Добавить retry + timeout config | Высокий |

---

## Приложение: Ключевые интерфейсы

### IActionHandler

```csharp
// src/Application/Orchestration/StepModels.cs:18-22
public interface IActionHandler
{
    string Type { get; }  // "ExecuteSql", "Explain", "Summarize", "BuildChart"
    Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct);
}
```

### IAiProvider

```csharp
// src/Infrastructure/AI/IAiProvider.cs
Task<string> GenerateAnswerAsync(string prompt, CancellationToken cancellationToken = default);
```

### ISqlExecutor

```csharp
// src/Application/Interfaces/ISqlExecutor.cs
Task<string> ExecuteAsync(long databaseId, string sql);
```

### IChatSummaryService

```csharp
Task<string> GetSummaryAsync(long chatId, CancellationToken ct);
Task<string> EnsureUpToDateAsync(long chatId, int recentWindow, CancellationToken ct);
```

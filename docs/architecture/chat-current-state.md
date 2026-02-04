# Chat — Current State (as-is)

**Дата аудита:** 2026-02-05
**Версия:** commit c38ed09 (main)

---

## 1. Scope

### Что анализировалось
- Модуль `MindIxDb/src/Api/` — контроллеры, SignalR hub, middleware
- Модуль `MindIxDb/src/Application/` — сервисы, DTO, интерфейсы, action handlers, orchestration
- Модуль `MindIxDb/src/Domain/` — entities, enums
- Модуль `MindIxDb/src/Infrastructure/` — AI провайдеры, SQL executors, observability
- Модуль `MindIxDb/src/Shared/` — exceptions, errors, utils

### Что считается "чатом"
Chat — функциональность, позволяющая пользователю задавать вопросы на естественном языке, получать SQL-запросы от LLM, выполнять их на целевой базе данных и видеть результаты (таблицы, графики, текстовые объяснения).

---

## 2. Entry points (как запрос попадает в систему)

### 2.1 Web API endpoints

| Method | Route | ReqDto | ResDto | Handler |
|--------|-------|--------|--------|---------|
| POST | `/api/chat` | `CreateChatReqDto` | `{ chatId: string }` | `ChatsController.Create` |
| GET | `/api/chat/{chatId}` | — | `ChatResDto` | `ChatsController.GetChat` |
| GET | `/api/chat/{chatId}/messages` | `page`, `limit` query | `PagedResult<MessageResDto>` | `ChatsController.GetMessages` |
| POST | `/api/chat/{chatId}/messages` | `CreateMessageReqDto` | `MessageResDto` | `ChatsController.CreateMessage` |
| GET | `/api/chat/my` | `page`, `limit` query | `List<UserChatListItemResDto>` | `ChatsController.GetMyChats` |
| GET | `/api/chat/by-organization/{orgId}` | `page`, `limit`, `projectId?`, `databaseId?` | `List<ChatResDto>` | `ChatsController.GetByOrganization` |

**Файл:** `MindIxDb/src/Api/Controllers/ChatsController.cs`

### 2.2 SignalR Hub

**Hub:** `ChatHub` (`/hubs/chat`)
**Файл:** `MindIxDb/src/Api/Hubs/ChatHub.cs`

| Метод (client → server) | Параметры | Описание |
|------------------------|-----------|----------|
| `JoinChatGroup(string hashChatId)` | encoded chat ID | Добавляет клиента в SignalR группу `chat_{chatId}` |
| `LeaveChatGroup(long chatId)` | decoded chat ID | Удаляет клиента из группы |
| `SendMessage(string hashChatId, string text)` | encoded chat ID + текст вопроса | Основная точка отправки сообщения; вызывает `ChatMessageProcessor.HandleUserMessageAsync` |

**Events (server → client):**

| Событие | Payload | Когда отправляется |
|---------|---------|-------------------|
| `newMessage` | `{ id, chatId, senderId, question, answer, status, error, createdAt }` | При сохранении user/bot message |
| `stepStarted` | `MessageStepDto` | При старте каждого шага оркестрации |
| `stepCompleted` | `{ messageId, stepId, type, status }` | При завершении шага |
| `messagePartAdded` | `MessagePartResDto` | При добавлении части ответа (Text/Table/Chart/Error) |
| `updateMessage` | `MessageResDto` (полный) | При финальном обновлении bot message |
| `updateStatus` | `UpdateStatusDto` | При смене статуса выполнения |

---

## 3. Core entities / data model

### 3.1 Chat
**Файл:** `src/Domain/Entities/Chat.cs`

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `long` | PK (internal), encoded для API |
| `ProjectId` | `long` | FK → Project |
| `OwnerId` | `Guid` | FK → User |
| `DatabaseId` | `long?` | FK → Database (nullable) |
| `Name` | `string` | Авто-генерируется при создании |
| `AccessType` | `ChatAccessType` | Private / Shared / Public |
| `CreatedAt` | `DateTime` | UTC |
| `Messages` | nav | Коллекция Message |
| `SharedWith` | nav | Коллекция SharedChatAccess |

### 3.2 Message
**Файл:** `src/Domain/Entities/Message.cs`

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK |
| `ChatId` | `long` | FK → Chat |
| `SenderId` | `Guid` | FK → User (или BotUserId) |
| `Question` | `string?` | Вопрос пользователя |
| `Answer` | `string?` | Финальный текстовый ответ бота |
| `Query` | `string?` | (legacy, не используется в новом flow) |
| `Explanation` | `string?` | (legacy) |
| `AiAnswer` | `string?` | Raw JSON ответ от LLM (orchestration plan) |
| `TableData` | `string?` | (legacy) |
| `Status` | `MessageStatus` | Pending / Answering / Success / Failed |
| `ErrorMessage` | `string?` | Текст ошибки при Status=Failed |
| `CreatedAt` | `DateTime` | UTC |
| `Steps` | nav | Коллекция MessageStep |
| `Parts` | nav | Коллекция MessagePart |

### 3.3 MessageStep
**Файл:** `src/Domain/Entities/MessageStep.cs`

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK |
| `MessageId` | `Guid` | FK → Message |
| `StepId` | `string` | ID шага из orchestration plan (e.g. "s1") |
| `Type` | `string` | ExecuteSql / BuildChart / Explain / Summarize / Answer |
| `ArgsJson` | `string?` | JSON аргументов шага |
| `OutputJson` | `string?` | Сериализованный StepResult |
| `Status` | `string` | Pending / Running / Success / Failed |
| `StartedAt` | `DateTime` | |
| `FinishedAt` | `DateTime?` | |
| `Error` | `string?` | Текст ошибки |

### 3.4 MessagePart
**Файл:** `src/Domain/Entities/MessagePart.cs`

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK |
| `MessageId` | `Guid` | FK → Message |
| `Order` | `int` | Порядок отображения |
| `Type` | `string` | Text / Table / Chart / Error |
| `PayloadJson` | `string` | JSON с данными для UI |
| `CreatedAt` | `DateTime` | |

### 3.5 TableResult
**Файл:** `src/Domain/Entities/TableResult.cs`

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK (используется как resultId в tableRef) |
| `MessageId` | `Guid` | FK |
| `ChatId` | `long` | Для проверки доступа |
| `ProjectId` | `long` | |
| `DatabaseId` | `long` | |
| `StepId` | `string` | |
| `ColumnsJson` | `string` | `[{ name, type }, ...]` |
| `RowsJson` | `string` | `[[val1, val2], ...]` |
| `RowCount` | `int` | |
| `Truncated` | `bool` | |
| `CreatedAt` | `DateTime` | |
| `ExpiresAt` | `DateTime?` | 7 дней по умолчанию |

### 3.6 ChatSummary
**Файл:** `src/Domain/Entities/ChatSummary.cs`

| Поле | Тип | Описание |
|------|-----|----------|
| `ChatId` | `long` | PK, FK → Chat |
| `SummaryText` | `string` | Краткий контекст диалога |
| `UpToMessageCreatedAtUtc` | `DateTime?` | До какого сообщения обновлён summary |
| `UpdatedAtUtc` | `DateTime` | |

### 3.7 SharedChatAccess
**Файл:** `src/Domain/Entities/SharedChatAccess.cs`

| Поле | Тип | Описание |
|------|-----|----------|
| `ChatId` | `long` | PK composite |
| `UserId` | `Guid` | PK composite |
| `Role` | `ChatRole` | Viewer / Editor |

### 3.8 Enums

| Enum | Файл | Значения |
|------|------|----------|
| `MessageStatus` | `src/Domain/Enums/MessageStatus.cs` | Pending=0, Answering=1, Success=2, Failed=3 |
| `ChatAccessType` | `src/Domain/Enums/ChatAccessType.cs` | Private=1, Shared=2, Public=3 |
| `ChatRole` | `src/Domain/Enums/ChatRole.cs` | Viewer=0, Editor=1 |
| `MessagePartType` | `src/Domain/Enums/MessagePartType.cs` | Text=1, Table=2, Chart=3, Error=4 |
| `AiModel` | `src/Domain/Enums/AiModel.cs` | Gpt35Turbo, Gpt4, Gpt41, Gpt41Mini, DeepSeekChat, GeminiPro |

---

## 4. DTO contracts

### Chat DTOs

| DTO | Поля | Использование |
|-----|------|---------------|
| `CreateChatReqDto` | `ProjectId`, `DatabaseId?` | POST /api/chat |
| `ChatResDto` | `Id`, `ProjectId`, `OrganizationId`, `DatabaseId?`, `Name`, `AccessType`, `CreatedAt` | GET responses |
| `UserChatListItemResDto` | То же + `OrganizationName`, `ProjectName` | GET /api/chat/my |

**Файлы:** `src/Application/DTOs/Chat/`

### Message DTOs

| DTO | Поля | Использование |
|-----|------|---------------|
| `CreateMessageReqDto` | `Question` | POST /api/chat/{id}/messages |
| `MessageResDto` | `Id`, `SenderId`, `Question`, `Answer`, `AiAnswer`, `Query`, `Explanation`, `TableData`, `CreatedAt`, `Status`, `ErrorMessage`, `Parts` | Response + SignalR `updateMessage` |
| `MessagePartResDto` | `Id`, `MessageId`, `Order`, `Type`, `PayloadJson`, `CreatedAt` | Внутри MessageResDto, SignalR `messagePartAdded` |
| `MessageStepDto` | `Id`, `StepId`, `Type`, `ArgsJson`, `OutputJson`, `Status`, `StartedAt`, `FinishedAt`, `Error` | SignalR `stepStarted` |
| `UpdateStatusDto` | `MessageId`, `Status`, `Detail?`, `UpdatedAt?` | SignalR `updateStatus` |

**Файлы:** `src/Application/DTOs/Message/`, `src/Domain/Entities/UpdateStatusDto.cs`

---

## 5. Services & responsibilities

| Service/Class | Responsibility | Called by | Calls | File path |
|--------------|----------------|-----------|-------|-----------|
| **ChatHub** | SignalR entry point, routing | SignalR clients | `ChatMessageProcessor` | `src/Api/Hubs/ChatHub.cs` |
| **ChatsController** | REST API для CRUD чатов и сообщений | HTTP clients | `ChatService`, `MessageService` | `src/Api/Controllers/ChatsController.cs` |
| **ChatService** | Создание/получение чатов, проверка доступа | Controller | `AppDbContext`, `AccessGuard` | `src/Application/Services/ChatService.cs` |
| **MessageService** | Получение/создание сообщений (REST) | Controller | `AppDbContext` | `src/Application/Services/MessageService.cs` |
| **ChatMessageProcessor** ⭐ | **Главный оркестратор**: обработка сообщения, вызов LLM, выполнение шагов, сохранение результатов | ChatHub | AI factory, PromptBuilder, SqlExecutor, ActionHandlers, ChatSummaryService, SignalR hub context | `src/Application/Services/ChatMessageProcessor.cs` |
| **ChatSummaryService** | Генерация/обновление краткого контекста чата | ChatMessageProcessor | AI factory, AppDbContext | `src/Application/Services/ChatSummaryService.cs` |
| **PromptBuilder** | Сборка промптов для LLM | ChatMessageProcessor | SchemaRevisionService | `src/Application/Services/PromptBuilder.cs` |
| **AiProviderFactory** | Создание AI провайдера по модели | ChatMessageProcessor, handlers | ActivatorUtilities | `src/Infrastructure/AI/AiProviderFactory.cs` |
| **OpenAiProvider** | Вызов OpenAI API | Factory | HttpClient, LangfuseTracing | `src/Infrastructure/AI/OpenAiProvider.cs` |
| **SqlExecutor** | Выполнение SQL на целевой БД | ExecuteSqlHandler | ConnectionStringBuilderFactory | `src/Infrastructure/SqlEngines/SqlExecutor.cs` |
| **ExecuteSqlHandler** | Обработка шага ExecuteSql | ChatMessageProcessor | SqlExecutor, SqlGuard | `src/Application/Actions/ExecuteSqlHandler.cs` |
| **BuildChartHandler** | Генерация ECharts spec | ChatMessageProcessor | — | `src/Application/Actions/BuildChartHandler.cs` |
| **ExplainHandler** | AI объяснение результата | ChatMessageProcessor | AI factory | `src/Application/Actions/ExplainHandler.cs` |
| **SummarizeHandler** | Итоговое резюме | ChatMessageProcessor | AI factory | `src/Application/Actions/SummarizeHandler.cs` |
| **AnswerHandler** | Прямой текстовый ответ | ChatMessageProcessor | AI factory | `src/Application/Actions/AnswerHandler.cs` |
| **SqlGuard** | Валидация SQL (только SELECT, LIMIT) | ExecuteSqlHandler | — | `src/Shared/Utils/SqlGuard.cs` |
| **TableDataCompactor** | Компактификация табличных данных для LLM | ExplainHandler, SummarizeHandler | — | `src/Application/Utils/TableDataCompactor.cs` |
| **LangfuseTracing** | Observability/tracing | ChatMessageProcessor, OpenAiProvider | OpenTelemetry | `src/Infrastructure/Observability/LangfuseTracing.cs` |

---

## 6. Chat pipeline — последовательность вызовов

### Mermaid Sequence Diagram

```mermaid
sequenceDiagram
    participant Client
    participant ChatHub
    participant ChatMessageProcessor as Processor
    participant PromptBuilder
    participant ChatSummaryService as Summary
    participant AiProvider as LLM
    participant ActionHandler as Handler
    participant SqlExecutor
    participant AppDbContext as DB

    Client->>ChatHub: SendMessage(hashChatId, text)
    ChatHub->>Processor: HandleUserMessageAsync(chatId, userId, text)

    Note over Processor: 1. Сохранение user message
    Processor->>DB: Add Message (Status=Success)
    Processor-->>Client: SignalR "newMessage" (user)

    Note over Processor: 2. Создание bot message
    Processor->>DB: Add Message (Status=Answering)
    Processor-->>Client: SignalR "newMessage" (bot)

    Note over Processor: 3. Сборка промпта
    Processor->>PromptBuilder: BuildIntro()
    Processor->>PromptBuilder: BuildSchemaDescription()
    Processor->>Summary: EnsureUpToDateAsync()
    Summary->>LLM: (update summary if needed)
    Processor->>PromptBuilder: BuildOrchestrationPrompt()

    Note over Processor: 4. Вызов LLM для плана
    Processor->>LLM: GenerateAnswerAsync(prompt)
    LLM-->>Processor: JSON { steps: [...] }

    Note over Processor: 5. Выполнение шагов
    loop Each step in plan
        Processor-->>Client: SignalR "stepStarted"
        Processor->>DB: Add MessageStep (Running)

        alt step.Type == "Answer"
            Note over Processor: Extract text from args
        else other types
            Processor->>Handler: HandleAsync(step, ctx)
            alt ExecuteSql
                Handler->>SqlExecutor: ExecuteAsync()
                SqlExecutor-->>Handler: JSON result
            else BuildChart/Explain/Summarize
                Handler->>LLM: GenerateAnswerAsync()
            end
        end

        Processor->>DB: Update MessageStep (Success/Failed)
        Processor->>DB: Add MessagePart
        Processor-->>Client: SignalR "messagePartAdded"
        Processor-->>Client: SignalR "stepCompleted"
    end

    Note over Processor: 6. Финализация
    Processor->>DB: Update Message (Status=Success/Failed, Answer)
    Processor-->>Client: SignalR "updateMessage"
```

### Нумерованный flow

1. **Вход:** `ChatHub.SendMessage(hashChatId, text)` → декодирует ID, получает userId из JWT
2. **Вызов оркестратора:** `ChatMessageProcessor.HandleUserMessageAsync(chatId, senderId, text)`
3. **Сохранение user message:** `SaveUserMessageAsync()` → Status=Success → `SignalR: newMessage`
4. **Создание bot message:** Status=Answering → `SignalR: newMessage`
5. **Получение контекста:** `GetChatContextAsync()` → projectId, databaseId
6. **Сборка промпта:**
   - `PromptBuilder.BuildIntro()` — системная роль
   - `PromptBuilder.BuildSchemaDescription()` — схема БД (через SchemaRevisionService)
   - `ChatSummaryService.EnsureUpToDateAsync()` — обновление summary если нужно
   - `PromptBuilder.BuildOrchestrationPrompt()` — финальный промпт
7. **Вызов LLM:** `AiProvider.GenerateAnswerAsync(prompt)` → сырой JSON plan
8. **Парсинг плана:** `JsonDocument.Parse()` → извлечение `steps[]`
9. **Цикл по шагам:**
   - `SignalR: stepStarted`
   - `PersistStepStartAsync()` → сохранение MessageStep
   - Если `Answer` — извлечение текста из args
   - Иначе — поиск handler (`_handlers.FirstOrDefault(h => h.Type == step.Type)`)
   - `handler.HandleAsync(step, ctx)` → StepResult
   - `PersistStepFinishAsync()` → обновление MessageStep
   - `EmitResultAsMessagePartAsync()` → создание MessagePart + `SignalR: messagePartAdded`
   - `SignalR: stepCompleted`
10. **Финализация:**
    - Определение `Message.Answer` (последний Summarize или Text)
    - `Message.Status = Success/Failed`
    - `SaveChangesAsync()`
    - `SignalR: updateMessage`

---

## 7. Context / Memory (как формируется контекст для LLM)

### Источники контекста

1. **System intro** (`PromptBuilder.BuildIntro()`):
   ```
   Ты — эксперт по базам данных и бизнес аналитик со стажем 10 лет...
   ```

2. **Schema description** (`PromptBuilder.BuildSchemaDescription()`):
   - Загружается через `SchemaRevisionService.GetSchemaForPromptAsync()`
   - Формат: таблицы с колонками, типами, PK/FK, описаниями

3. **Chat summary** (`ChatSummaryService.EnsureUpToDateAsync()`):
   - Краткий контекст предыдущего диалога
   - Обновляется автоматически при каждом сообщении (если `Chat:SummaryEnabled=true`)
   - Лимит: последние N сообщений (`Chat:SummaryRecentWindow`, default=12)
   - Максимум символов: `Chat:SummaryMaxChars` (default=900)

4. **Rules:**
   ```
   Только SELECT; всегда LIMIT; JSON строго по схеме;
   ```

### Лимиты
- **Summary window:** 12 последних сообщений
- **Summary max chars:** 900 символов
- **Нет explicit token limit** — полагается на LLM truncation

### Отсутствует
- RAG (retrieval)
- Явное управление токенами
- Few-shot примеры (кроме inline в промпте)

---

## 8. SQL generation / execution

### Генерация SQL

**Где:** LLM генерирует план с шагом `ExecuteSql` → `args.sql`

**Промпт-инструкции:**
- Только SELECT, никаких DML/DDL
- Всегда добавлять LIMIT
- Строгий JSON без markdown

### Валидация SQL

**Файл:** `src/Shared/Utils/SqlGuard.cs`

```csharp
public static string EnsureSelectWithLimit(string sql, int limit)
{
    // 1. Проверка: начинается с SELECT или WITH
    // 2. Проверка: нет UPDATE/DELETE/INSERT/ALTER/DROP/TRUNCATE/MERGE/COPY
    // 3. Проверка: нет multiple statements (;)
    // 4. Авто-добавление LIMIT если отсутствует
}
```

### Выполнение SQL

**Flow:**
1. `ExecuteSqlHandler.HandleAsync()` → `SqlGuard.EnsureSelectWithLimit(sql, rowLimit)`
2. `SqlExecutor.ExecuteAsync(databaseId, safeSql)`
3. Получение Database entity → расшифровка пароля → построение connection string
4. `IQueryEngine.ExecuteQueryAsync()` (PostgresQueryEngine / MySqlQueryEngine)
5. Результат: JSON `{ columns, rows, rowCount, truncated }`

**Поддерживаемые БД:**
- PostgreSQL (основная)
- MySQL

### Что возвращается фронту

**Table MessagePart payload:**
```json
{
  "stepId": "s1",
  "title": "Result (s1)",
  "columns": [{ "name": "col1", "type": "String" }],
  "tableRef": {
    "resultId": "guid",
    "preview": [[row1], [row2]],
    "previewLimit": 30,
    "rowCount": 100,
    "truncated": true
  }
}
```

---

## 9. Persistence (что сохраняется и когда)

### При каждом user message

| Шаг | Entity | Когда | Транзакция |
|-----|--------|-------|------------|
| 1 | `Message` (user) | Сразу при получении | Отдельный SaveChanges |
| 2 | `Message` (bot, Status=Answering) | До вызова LLM | Отдельный SaveChanges |
| 3 | `MessageStep` (Running) | При старте каждого шага | Отдельный SaveChanges |
| 4 | `MessageStep` (Success/Failed) | После выполнения шага | Отдельный SaveChanges |
| 5 | `TableResult` | Для ExecuteSql результатов | Вместе с MessagePart |
| 6 | `MessagePart` | После каждого шага | Отдельный SaveChanges |
| 7 | `Message` (bot, Status=Success/Failed) | В конце | Отдельный SaveChanges |
| 8 | `ChatSummary` | Если нужно обновление | Отдельный SaveChanges |

### Особенности
- **Нет единой транзакции** — каждый SaveChanges отдельно
- Частичный результат сохраняется даже при ошибке
- `Message.AiAnswer` хранит raw JSON от LLM

---

## 10. Error handling

### Middleware

**Файл:** `src/Api/Middlewares/ExceptionHandlingMiddleware.cs`

```csharp
catch (CustomException ex)
{
    context.Response.StatusCode = 400;
    await context.Response.WriteAsJsonAsync(ex.Errors);
}
catch (Exception ex)
{
    context.Response.StatusCode = 500;
    await context.Response.WriteAsJsonAsync(new[] {
        new CustomError(ErrorCode.Unknown, ex.Message)
    });
}
```

### CustomException / CustomError

**Файлы:** `src/Shared/Exceptions/CustomException.cs`, `src/Shared/Errors/CustomError.cs`

```csharp
public class CustomError
{
    public int ErrorCode { get; }
    public string Error { get; }      // Enum name
    public string Message { get; }    // Description
}
```

### Chat-specific errors

| ErrorCode | Когда |
|-----------|-------|
| `ChatNotFound` | Chat не найден по ID |
| `Forbidden` | Нет доступа к private/shared чату |
| `InvalidSql` | SQL не прошёл валидацию (не используется в SqlGuard — там InvalidOperationException) |

### Ошибки в pipeline

При ошибке внутри step loop:
1. `MessageStep.Status = "Failed"`, `MessageStep.Error = ex.Message`
2. `MessagePart` типа "Error" добавляется с JSON `{ stepId, message }`
3. Exception пробрасывается → `Message.Status = Failed`, `Message.ErrorMessage = ex.Message`
4. SignalR: `updateMessage` с финальным статусом

---

## 11. DI & configuration

### Регистрация сервисов

**Файл:** `src/Api/Extensions/ServiceCollectionExtensions.cs`

```csharp
// Chat services
services.AddScoped<IChatService, ChatService>();
services.AddScoped<IMessageService, MessageService>();
services.AddScoped<IChatMessageProcessor, ChatMessageProcessor>();
services.AddScoped<IChatSummaryService, ChatSummaryService>();
services.AddScoped<IPromptBuilder, PromptBuilder>();

// AI
services.AddScoped<IAiProviderFactory, AiProviderFactory>();

// SQL
services.AddTransient<ISqlExecutor, SqlExecutor>();
services.AddScoped<PostgresExecutor>();
services.AddScoped<MySqlExecutor>();

// Action Handlers
services.AddScoped<IActionHandler, ExecuteSqlHandler>();
services.AddScoped<IActionHandler, ExplainHandler>();
services.AddScoped<IActionHandler, SummarizeHandler>();
services.AddScoped<IActionHandler, AnswerHandler>();
services.AddScoped<IActionHandler, BuildChartHandler>();

// Observability
services.AddSingleton<LangfuseTracing>();
```

### Конфигурация (appsettings.json)

| Ключ | Описание |
|------|----------|
| `ConnectionStrings:Default` | PostgreSQL для app DB |
| `Jwt:SecretKey`, `Jwt:Issuer`, `Jwt:Audience` | JWT auth |
| `System:BotUserId` | GUID бота (seeded) |
| `System:BaseUrl` | Base URL API |
| `OpenAI:ApiKey` | OpenAI API key |
| `Gemini:ApiKey` | Google Gemini key |
| `DeepSeek:ApiKey` | DeepSeek key |
| `Chat:SummaryEnabled` | (default true) |
| `Chat:SummaryRecentWindow` | (default 12) |
| `Chat:SummaryMaxChars` | (default 900) |
| `Langfuse:Enabled`, `Langfuse:Host`, `Langfuse:PublicKey`, `Langfuse:SecretKey` | Tracing |

### Program.cs highlights

```csharp
builder.Services.AddSignalR();
app.MapHub<ChatHub>("/hubs/chat");
app.UseMiddleware<ExceptionHandlingMiddleware>();
```

---

## 12. What is implemented vs missing

### ✅ Implemented

- SignalR real-time messaging
- AI orchestration с multi-step планом (ExecuteSql, BuildChart, Explain, Summarize, Answer)
- SQL validation (SELECT only, auto LIMIT)
- Поддержка PostgreSQL и MySQL
- ECharts chart generation
- Chat summary (auto-updating context)
- Access control (Private/Shared/Public chats)
- TableResult persistence с preview
- Langfuse/OpenTelemetry tracing
- Multiple AI providers (OpenAI, Gemini, DeepSeek)
- HashID encoding для public IDs
- Step-by-step progress events
- Error handling с MessagePart типа Error

### ❌ Missing / Not found

| Функционал | Статус |
|------------|--------|
| **Replanning** | Нет — если LLM вернул некорректный план, нет retry/replan |
| **StepResult validation** | Нет контракта/схемы для StepResult — свободный формат |
| **Controller-based message sending** | `POST /api/chat/{id}/messages` создаёт message, но **не вызывает ChatMessageProcessor** — только заглушка |
| **Auto-summary trigger** | Только при новом сообщении, нет batch/cron |
| **Token counting/truncation** | Нет явного управления — полагается на LLM |
| **RAG / document retrieval** | Нет |
| **Retry logic для LLM calls** | Нет — single attempt |
| **Rate limiting для chat** | Нет |
| **Message editing/deletion** | Нет |
| **Streaming response** | Нет — ответ LLM приходит целиком |
| **MSSQL support** | Enum есть, executor не найден |
| **Public chat access без auth** | Enum есть, логика в ChatService только для Private/Shared |
| **Pagination в history для LLM** | Нет — summary заменяет |

---

## 13. File index (ключевые файлы)

| Файл | Описание |
|------|----------|
| `src/Api/Hubs/ChatHub.cs` | SignalR entry point |
| `src/Api/Controllers/ChatsController.cs` | REST API |
| `src/Application/Services/ChatMessageProcessor.cs` | ⭐ Главный оркестратор |
| `src/Application/Services/ChatService.cs` | CRUD чатов |
| `src/Application/Services/MessageService.cs` | CRUD сообщений (REST) |
| `src/Application/Services/ChatSummaryService.cs` | Управление summary |
| `src/Application/Services/PromptBuilder.cs` | Сборка промптов |
| `src/Application/Orchestration/StepModels.cs` | Step, StepResult, OrchestrationContext, IActionHandler |
| `src/Application/Actions/ExecuteSqlHandler.cs` | Выполнение SQL |
| `src/Application/Actions/BuildChartHandler.cs` | Генерация графиков |
| `src/Application/Actions/ExplainHandler.cs` | AI объяснение |
| `src/Application/Actions/SummarizeHandler.cs` | AI резюме |
| `src/Application/Actions/AnswerHandler.cs` | Прямой текстовый ответ |
| `src/Application/Utils/TableDataCompactor.cs` | Компактификация данных для LLM |
| `src/Shared/Utils/SqlGuard.cs` | SQL валидация |
| `src/Infrastructure/AI/AiProviderFactory.cs` | Factory для AI провайдеров |
| `src/Infrastructure/AI/OpenAiProvider.cs` | OpenAI integration |
| `src/Infrastructure/SqlEngines/SqlExecutor.cs` | Выполнение SQL |
| `src/Infrastructure/SqlEngines/PostgresExecutor.cs` | PostgreSQL implementation |
| `src/Infrastructure/Observability/LangfuseTracing.cs` | Tracing |
| `src/Domain/Entities/Chat.cs` | Chat entity |
| `src/Domain/Entities/Message.cs` | Message entity |
| `src/Domain/Entities/MessageStep.cs` | MessageStep entity |
| `src/Domain/Entities/MessagePart.cs` | MessagePart entity |
| `src/Domain/Entities/TableResult.cs` | TableResult entity |
| `src/Domain/Entities/ChatSummary.cs` | ChatSummary entity |
| `src/Application/DTOs/Message/MessageResDto.cs` | Message response DTO |
| `src/Application/DTOs/Chat/ChatResDto.cs` | Chat response DTO |
| `src/Api/Extensions/ServiceCollectionExtensions.cs` | DI registration |
| `src/Api/Middlewares/ExceptionHandlingMiddleware.cs` | Error handling |
| `src/Shared/Exceptions/CustomException.cs` | Exception class |
| `src/Shared/Errors/ErrorCode.cs` | Error codes enum |

---

**Конец отчёта.**

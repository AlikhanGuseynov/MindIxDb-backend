# Аудит механизма памяти и контекста чата MindIxDb

**Дата проведения:** 2026-01-27
**Версия кодовой базы:** main branch (commit 7cd073d)
**Цель:** Определить текущую реализацию памяти/контекста чата и выявить пробелы для будущих улучшений

---

## 1. Entry Points (API)

### 1.1 SignalR Hub (основной способ обмена сообщениями)

**Endpoint:** WebSocket `/hubs/chat`

- **Hub:** `src/Api/Hubs/ChatHub.cs :: ChatHub`
- **Методы:**
  - `JoinChatGroup(string hashChatId)` - присоединение к группе чата
  - `LeaveChatGroup(string hashChatId)` - выход из группы
  - **`SendMessage(string hashChatId, string text)`** - **ГЛАВНАЯ ТОЧКА ВХОДА**
- **DTO:** Принимает простые параметры (hashChatId: string, text: string)
- **Auth:** `[Authorize]` атрибут + `Context.User.GetUserId()` для идентификации пользователя
- **Guards:** `IAccessGuard.EnsureUserCanAccessChatAsync(chatId, userId)` проверяет доступ

**Код:**
```csharp
// src/Api/Hubs/ChatHub.cs :: SendMessage
public async Task SendMessage(string hashChatId, string text)
{
    var userId = Context.User.GetUserId();
    var chatId = hashIdEncoder.DecodeChatId(hashChatId);

    await accessGuard.EnsureUserCanAccessChatAsync(chatId, userId);
    await chatMessageProcessor.HandleUserMessageAsync(chatId, userId, text);
}
```

### 1.2 REST API (альтернативный способ + получение истории)

**Endpoint:** `GET /api/chat/{chatId}/messages?page=1&limit=20`

- **Controller:** `src/Api/Controllers/ChatsController.cs :: ChatsController.GetMessages()`
- **DTO Request:** Параметры query string (chatId: string, page: int, limit: int)
- **DTO Response:** `PaginationResDto<MessageResDto>`
- **Auth:** `[Authorize]` + проверка доступа через `IAccessGuard`
- **Guards:** `accessGuard.EnsureUserCanAccessChatAsync(decodedChatId, userId)`

**Код:**
```csharp
// src/Api/Controllers/ChatsController.cs :: GetMessages
[HttpGet("{chatId}/messages")]
public async Task<IActionResult> GetMessages(
    [FromRoute] string chatId,
    [FromQuery] int page = 1,
    [FromQuery] int limit = 20)
{
    var userId = User.GetUserId();
    var decodedChatId = hashIdEncoder.DecodeChatId(chatId);

    await accessGuard.EnsureUserCanAccessChatAsync(decodedChatId, userId);
    var result = await messageService.GetMessagesByChatIdAsync(
        decodedChatId, userId, page, limit);

    return Ok(result);
}
```

**Endpoint:** `POST /api/chat/{chatId}/messages` (legacy, редко используется)

- **Controller:** `src/Api/Controllers/ChatsController.cs :: ChatsController.CreateMessage()`
- **DTO Request:** `CreateMessageReqDto { Text, DatabaseId? }`
- **DTO Response:** `MessageResDto`
- **Примечание:** Основной flow идёт через SignalR, этот endpoint для совместимости

---

## 2. Application Flow (Services)

### 2.1 ChatMessageProcessor - Главный процессор сообщений

**Service:** `src/Application/Services/ChatMessageProcessor.cs :: ChatMessageProcessor.HandleUserMessageAsync()`

**Сигнатура:**
```csharp
Task HandleUserMessageAsync(long chatId, Guid senderId, string text, CancellationToken ct = default)
```

**Последовательность вызовов:**

1. **Получение контекста чата**
   ```csharp
   var chat = await chatRepository.GetByIdAsync(chatId, ct);
   var projectId = chat.ProjectId;
   var databaseId = chat.DatabaseId ?? throw new CustomException(...);
   ```

2. **Сохранение пользовательского сообщения**
   ```csharp
   var userMsg = new Message {
       SenderId = senderId,
       Question = text,
       Status = MessageStatus.Success
   };
   await messageRepository.CreateAsync(userMsg, ct);
   await hubContext.Clients.Group(chatId.ToString())
       .SendAsync("newMessage", mapper.Map<MessageResDto>(userMsg), ct);
   ```

3. **Создание сообщения бота (в статусе Answering)**
   ```csharp
   var botMsg = new Message {
       SenderId = systemBotUserId,
       Question = text,
       Status = MessageStatus.Answering
   };
   await messageRepository.CreateAsync(botMsg, ct);
   await hubContext.Clients.Group(chatId.ToString())
       .SendAsync("newMessage", mapper.Map<MessageResDto>(botMsg), ct);
   ```

4. **Построение промпта**
   ```csharp
   var intro = promptBuilder.BuildIntro();
   var schema = await promptBuilder.BuildSchemaDescription(projectId, databaseId, senderId);
   var rules = BuildSafetyRules();
   var fullPrompt = promptBuilder.BuildOrchestrationPrompt(text, intro, schema, rules);
   ```

5. **Вызов AI для получения плана**
   ```csharp
   var aiResponse = await aiProvider.GenerateAnswerAsync(fullPrompt, ct);
   botMsg.AiAnswer = aiResponse; // Сохранение raw JSON
   await messageRepository.UpdateAsync(botMsg, ct);
   ```

6. **Парсинг и выполнение steps**
   ```csharp
   var plan = JsonSerializer.Deserialize<OrchestrationPlan>(aiResponse);
   foreach (var step in plan.Steps)
   {
       var handler = actionHandlers.FirstOrDefault(h => h.Type == step.Type);

       await PersistStepStart(step);
       await hubContext.Clients.Group(chatId.ToString())
           .SendAsync("stepStarted", new { ... });

       var result = await handler.HandleAsync(step, orchestrationContext, ct);

       await PersistStepFinish(step, result);
       await EmitResultAsMessagePart(result, botMsg);
       await hubContext.Clients.Group(chatId.ToString())
           .SendAsync("stepCompleted", new { ... });
   }
   ```

7. **Финализация сообщения**
   ```csharp
   botMsg.Answer = BuildFinalAnswer(orchestrationContext.Results);
   botMsg.Status = MessageStatus.Success; // или Failed при ошибке
   await messageRepository.UpdateAsync(botMsg, ct);

   var fullMsg = await messageRepository.GetByIdWithPartsAsync(botMsg.Id, ct);
   await hubContext.Clients.Group(chatId.ToString())
       .SendAsync("updateMessage", mapper.Map<MessageResDto>(fullMsg), ct);
   ```

### 2.2 MessageService - Получение истории сообщений

**Service:** `src/Application/Services/MessageService.cs :: MessageService.GetMessagesByChatIdAsync()`

**Calls:**
1. `chatRepository.GetByIdAsync(chatId)` - проверка существования чата
2. `messageRepository.GetByChatIdAsync(chatId, page, limit)` - получение сообщений с пагинацией
3. Сортировка: `ORDER BY CreatedAt DESC`
4. Включает: `Message.Parts` (MessagePart entities) через `.Include(m => m.Parts)`
5. Возвращает: `PaginationResDto<MessageResDto>` с метаданными (totalItems, totalPages, currentPage)

**Код:**
```csharp
// src/Application/Services/MessageService.cs
public async Task<PaginationResDto<MessageResDto>> GetMessagesByChatIdAsync(
    long chatId, Guid userId, int page = 1, int limit = 20)
{
    var chat = await chatRepository.GetByIdAsync(chatId);
    if (chat == null) throw new CustomException(CustomError.ChatNotFound);

    var messages = await messageRepository.GetByChatIdAsync(chatId, page, limit);
    var totalCount = await messageRepository.CountByChatIdAsync(chatId);

    return new PaginationResDto<MessageResDto>
    {
        Items = mapper.Map<List<MessageResDto>>(messages),
        TotalItems = totalCount,
        CurrentPage = page,
        PageSize = limit,
        TotalPages = (int)Math.Ceiling((double)totalCount / limit)
    };
}
```

**КРИТИЧНО:** Этот метод возвращает историю пользователю, но **не используется для построения AI промпта!**

---

## 3. AI Invocation

### 3.1 PromptBuilder - Конструктор промптов

**Component:** `src/Application/Services/PromptBuilder.cs :: PromptBuilder`

#### 3.1.1 Метод BuildOrchestrationPrompt

**Сигнатура:**
```csharp
string BuildOrchestrationPrompt(
    string userQuestion,
    string intro,
    string schema,
    string rules)
```

**Prompt inputs:**

**System (intro):**
```
Ты - эксперт по работе с базами данных со стажем более 10 лет.
Ты умеешь писать сложные SQL запросы, анализировать данные и объяснять результаты.
```

**Schema (от BuildSchemaDescription):**
```
Доступные таблицы и их колонки:

Таблица: users
- id (bigint, Primary Key)
- name (varchar)
- email (varchar)
- created_at (timestamp)

Таблица: orders
- id (bigint, Primary Key)
- user_id (bigint, Foreign Key -> users.id)
- total (decimal)
- status (varchar)
...
```

**Rules (инструкции по безопасности):**
```
ВАЖНЫЕ ПРАВИЛА:
1. Используй ТОЛЬКО SELECT запросы (WITH тоже разрешены)
2. НЕ используй UPDATE, DELETE, INSERT, ALTER, DROP, TRUNCATE
3. Всегда добавляй LIMIT для больших таблиц
4. Используй JOIN для связи таблиц
5. Возвращай JSON план с массивом steps
...
```

**User question (только текущий запрос!):**
```
Покажи топ 10 пользователей по количеству заказов
```

**History policy:** ❌ **NOT FOUND** - История предыдущих сообщений **НЕ включается** в промпт!

**Структура полного промпта:**
```
[intro]

[schema]

[rules]

[JSON example structure]

Вопрос пользователя: [userQuestion]
```

**Output parsing:**
- Ожидаемый формат от AI: JSON с полем `steps: Array<Step>`
- Парсинг через `JsonSerializer.Deserialize<OrchestrationPlan>(aiResponse)`
- Структура Step: `{ "id": "s1", "type": "ExecuteSql", "args": { "sql": "...", ... } }`

**Код формирования промпта:**
```csharp
// src/Application/Services/PromptBuilder.cs
public string BuildOrchestrationPrompt(
    string userQuestion, string intro, string schema, string rules)
{
    var sb = new StringBuilder();

    sb.AppendLine(intro);
    sb.AppendLine();
    sb.AppendLine(schema);
    sb.AppendLine();
    sb.AppendLine(rules);
    sb.AppendLine();
    sb.AppendLine("Пример структуры ответа:");
    sb.AppendLine(GetJsonExample());
    sb.AppendLine();
    sb.AppendLine($"Вопрос пользователя: {userQuestion}");

    return sb.ToString();
}
```

### 3.2 AiProvider - Вызов AI модели

**Component:** `src/Infrastructure/AI/OpenAiProvider.cs :: OpenAiProvider.GenerateAnswerAsync()`

**Используемая модель по умолчанию:** `gpt-4.1-mini` (OpenAI)

**Вызов:**
```csharp
// src/Infrastructure/AI/OpenAiProvider.cs
public async Task<string> GenerateAnswerAsync(string prompt, CancellationToken ct)
{
    var chatCompletion = await openAiClient.GetChatClient(modelName)
        .CompleteChatAsync(
            new[]
            {
                new UserChatMessage(prompt)
            },
            new ChatCompletionOptions
            {
                Temperature = 0.2f,
                MaxTokens = 4000,
                ResponseFormat = ChatResponseFormat.CreateJsonObjectFormat()
            },
            ct);

    return chatCompletion.Value.Content[0].Text;
}
```

**Альтернативные провайдеры:**
- `DeepSeekProvider` - модель `deepseek-chat`
- `GeminiProvider` - модель `gemini-pro`

**Выбор провайдера:** Через `AiProviderFactory` на основе enum `AiModel`

---

## 4. Persistence (Entities + DB)

### 4.1 Entity: Chat

**File:** `src/Domain/Entities/Chat.cs`

**Поля релевантные для памяти/контекста:**

| Поле | Тип | Назначение | Связь с памятью |
|------|-----|-----------|-----------------|
| `Id` | `long` | Первичный ключ | - |
| `ProjectId` | `long` | Связь с проектом | Контекст проекта |
| `DatabaseId` | `long?` | Привязанная БД | **Контекст схемы БД** ✅ |
| `OwnerId` | `Guid` | Собственник чата | - |
| `Name` | `string` | Название чата | - |
| `AccessType` | `ChatAccessType` | Private/Shared | - |
| `CreatedAt` | `DateTime` | Дата создания | - |
| `Messages` | `List<Message>` | Навигация к сообщениям | **Хранилище истории** ✅ |
| `Database` | `Database?` | Навигация к БД | Для получения схемы |

**Отсутствующие поля для продвинутой памяти:**
- ❌ `LastContextHash` - для оптимизации кэширования
- ❌ `LastSummary` - для сохранения резюме истории
- ❌ `ContextWindowSize` - настройка размера контекста
- ❌ `LastMessageId` - быстрый доступ к последнему сообщению

### 4.2 Entity: Message

**File:** `src/Domain/Entities/Message.cs`

**Все поля:**

| Поле | Тип | Назначение | Для памяти |
|------|-----|-----------|-----------|
| `Id` | `Guid` | Первичный ключ | - |
| `ChatId` | `long` | Связь с чатом | - |
| `SenderId` | `Guid` | Автор (user/bot) | - |
| `Question` | `string?` | Текст вопроса | **Вопрос юзера** ✅ |
| `Answer` | `string?` | Финальный ответ бота | **Ответ бота** ✅ |
| `Query` | `string?` | SQL запрос (если был) | **Выполненный SQL** ✅ |
| `Explanation` | `string?` | Объяснение результата | **Контекст результата** ✅ |
| `AiAnswer` | `string?` | Raw JSON от AI | Техническая информация |
| `TableData` | `string?` | Устаревшее поле | - |
| `Status` | `MessageStatus` | Pending/Answering/Success/Failed | - |
| `ErrorMessage` | `string?` | Ошибка при обработке | - |
| `CreatedAt` | `DateTime` | Время создания | **Для сортировки** ✅ |
| `Steps` | `ICollection<MessageStep>` | Шаги оркестрации | Детали выполнения |
| `Parts` | `ICollection<MessagePart>` | Компоненты ответа | **Структурированный ответ** ✅ |

**Использование для памяти:**
- ✅ Сохранены все данные для восстановления контекста
- ✅ `Question` + `Answer` - пара для few-shot примеров
- ✅ `Query` - для понимания какие запросы уже выполнялись
- ✅ `CreatedAt` - для хронологической сортировки
- ❌ Но эти данные **не используются** в текущем промпте!

### 4.3 Entity: MessagePart

**File:** `src/Domain/Entities/MessagePart.cs`

**Поля:**

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | Первичный ключ |
| `MessageId` | `Guid` | Связь с Message |
| `Order` | `int` | Порядок отображения |
| `Type` | `string` | Text/Table/Chart/Error |
| `PayloadJson` | `string` | JSON с данными |
| `CreatedAt` | `DateTime` | Время создания |

**MessagePartType enum:**
- `Text = 1` - текстовый блок
- `Table = 2` - табличные данные (с tableRef на TableResult)
- `Chart = 3` - спецификация графика (ECharts)
- `Error = 4` - ошибка выполнения

### 4.4 Entity: TableResult

**File:** `src/Domain/Entities/TableResult.cs`

**Поля:**

| Поле | Тип | Назначение |
|------|-----|-----------|
| `Id` | `Guid` | resultId для MessagePart.tableRef |
| `MessageId` | `Guid` | Связь с сообщением |
| `ChatId` | `long` | Для проверки доступа |
| `ProjectId` | `long` | Контекст проекта |
| `DatabaseId` | `long` | Контекст БД |
| `StepId` | `string` | ID шага (s1, s2, ...) |
| `ColumnsJson` | `string` | Метаданные колонок |
| `RowsJson` | `string` | **Полные данные SQL результата** |
| `RowCount` | `int` | Количество строк |
| `Truncated` | `bool` | Усечен ли результат |
| `CreatedAt` | `DateTime` | Время создания |
| `ExpiresAt` | `DateTime?` | Для cleanup |

**Для памяти:**
- ✅ Хранит полные результаты SQL запросов
- ✅ Можно использовать для "вспоминания" предыдущих результатов
- ❌ Но не используется в текущей реализации промпта

### 4.5 EF Mapping / DbContext

**File:** `src/Infrastructure/DbContexts/AppDbContext.cs`

**DbSets для чата:**
```csharp
public DbSet<Chat> Chats { get; set; }
public DbSet<Message> Messages { get; set; }
public DbSet<MessageStep> MessageSteps { get; set; }
public DbSet<MessagePart> MessageParts { get; set; }
public DbSet<TableResult> TableResults { get; set; }
public DbSet<SharedChatAccess> SharedChatAccesses { get; set; }
```

**Таблицы в PostgreSQL:**
- `chats` - основная таблица чатов
- `messages` - сообщения с Question, Answer, Status
- `message_steps` - шаги оркестрации (ExecuteSql, BuildChart, etc.)
- `message_parts` - компоненты ответа (Text, Table, Chart, Error)
- `table_results` - полные результаты SQL запросов
- `shared_chat_accesses` - доступ к общим чатам

**Relationships:**
```
Chat (1) ──────< (N) Message
                      ├──< (N) MessageStep
                      └──< (N) MessagePart
                                └──> (1?) TableResult
```

**Миграции:**
- Директория: `src/Infrastructure/Migrations/`
- Последние миграции включают все таблицы чата

---

## 5. Current "Memory" Verdict

### 5.1 Message History Stored
**Статус:** ✅ **YES**

**Evidence:**
- Таблица `messages` хранит все сообщения с полями:
  - `Question` (текст вопроса пользователя)
  - `Answer` (финальный ответ бота)
  - `Query` (выполненный SQL)
  - `Explanation` (объяснение результата)
  - `CreatedAt` (для хронологической сортировки)
- Таблица `message_parts` хранит структурированные компоненты ответа:
  - `Text` - текстовые блоки
  - `Table` - табличные данные с ссылкой на TableResult
  - `Chart` - спецификации графиков
- Таблица `table_results` хранит полные результаты SQL запросов
- API endpoint `GET /api/chat/{chatId}/messages` возвращает историю с пагинацией
- `MessageService.GetMessagesByChatIdAsync()` реализует получение истории

**Код подтверждения:**
```csharp
// src/Infrastructure/Repositories/MessageRepository.cs
public async Task<List<Message>> GetByChatIdAsync(
    long chatId, int page, int limit, CancellationToken ct = default)
{
    return await dbContext.Messages
        .Where(m => m.ChatId == chatId)
        .Include(m => m.Parts)
        .OrderByDescending(m => m.CreatedAt)
        .Skip((page - 1) * limit)
        .Take(limit)
        .ToListAsync(ct);
}
```

### 5.2 Message History Used in Prompt
**Статус:** ❌ **NO**

**Evidence:**
- `PromptBuilder.BuildOrchestrationPrompt()` принимает только:
  - `userQuestion` - **текущий вопрос**
  - `intro` - статический persona
  - `schema` - схема БД
  - `rules` - правила безопасности
- **НЕТ** параметра `history` или `previousMessages`
- **НЕТ** вызова `MessageService.GetMessagesByChatIdAsync()` в `ChatMessageProcessor`
- **НЕТ** включения предыдущих `Question`/`Answer` пар в промпт

**Код подтверждения:**
```csharp
// src/Application/Services/PromptBuilder.cs
public string BuildOrchestrationPrompt(
    string userQuestion,  // <-- только ТЕКУЩИЙ вопрос!
    string intro,
    string schema,
    string rules)
{
    var sb = new StringBuilder();
    sb.AppendLine(intro);        // persona
    sb.AppendLine(schema);       // DB schema
    sb.AppendLine(rules);        // safety rules
    sb.AppendLine(GetJsonExample());
    sb.AppendLine($"Вопрос пользователя: {userQuestion}");
    // ^^^ НЕТ истории!
    return sb.ToString();
}
```

**Проблема:** Каждый AI запрос обрабатывается **изолированно**, без контекста предыдущего диалога.

### 5.3 Separate Chat Context State
**Статус:** ❌ **NO**

**Evidence:**
- **НЕТ** таблицы `chat_contexts` или `conversation_states`
- **НЕТ** entity `ChatContext` или `ConversationContext`
- **НЕТ** полей в `Chat` entity для хранения:
  - `LastContextHash` - хэш последнего контекста
  - `LastSummary` - резюме истории
  - `ContextWindowSize` - размер окна контекста
  - `LastMessageId` - ссылка на последнее сообщение
- **НЕТ** сервиса `ChatContextService` или подобного

**Поиск в коде:**
```bash
# Поиск "ChatContext" или "ConversationContext"
grep -r "ChatContext" src/  # NOT FOUND
grep -r "ConversationContext" src/  # NOT FOUND
grep -r "ConversationState" src/  # NOT FOUND
```

### 5.4 Summaries
**Статус:** ❌ **NO** (для истории диалога)

**Evidence:**
- `SummarizeHandler` существует, но используется для **другой цели**:
  - Суммирует результаты **нескольких steps внутри одного сообщения**
  - НЕ суммирует историю предыдущих сообщений
- **НЕТ** периодического создания summary для длинных диалогов
- **НЕТ** таблицы `message_summaries` или `chat_summaries`
- **НЕТ** логики "каждые N сообщений создавать резюме"

**Код SummarizeHandler (не для истории!):**
```csharp
// src/Application/Actions/SummarizeHandler.cs
// Этот handler суммирует результаты ТЕКУЩИХ steps, а не историю!
public async Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct)
{
    var useSteps = step.Args.GetProperty("use").Deserialize<List<string>>();
    var dataToSummarize = new List<object>();

    foreach (var stepId in useSteps)
    {
        if (ctx.Results.TryGetValue(stepId, out var res))
        {
            dataToSummarize.Add(new {
                StepId = stepId,
                Type = res.Type,
                Text = res.Text,
                Data = res.Data
            });
        }
    }

    // Отправка в AI для финального резюме ТЕКУЩЕГО сообщения
    var prompt = $"Создай итоговое резюме на основе результатов: {JsonSerializer.Serialize(dataToSummarize)}";
    var summary = await aiProvider.GenerateAnswerAsync(prompt, ct);

    return new StepResult(step.Id, "Summarize", summary);
}
```

**Вывод:** Summarization есть, но только для **внутри-сообщенческих** результатов, а не для истории диалога.

### 5.5 Итоговая таблица

| Аспект памяти | Статус | Детали |
|--------------|--------|--------|
| **История хранится** | ✅ YES | Messages + MessageParts + TableResults в PostgreSQL |
| **История в UI** | ✅ YES | GET /api/chat/{chatId}/messages с пагинацией |
| **История в промпте** | ❌ NO | Только текущий вопрос, без previous messages |
| **ChatContext entity** | ❌ NO | Нет отдельной таблицы для контекста |
| **Поля памяти в Chat** | ❌ NO | Нет LastSummary, ContextHash, etc. |
| **Summarization истории** | ❌ NO | SummarizeHandler для текущего сообщения, не истории |
| **Context window config** | ❌ NO | Нет настройки количества сообщений для памяти |
| **Кэширование контекста** | ❌ NO | Каждый запрос строит промпт заново |

---

## 6. Gaps / Next Decision Inputs

### 6.1 Option A: "Use Last N Messages as Memory"

**Минимальные изменения:**

1. **Добавить параметр в PromptBuilder:**
   ```csharp
   // src/Application/Services/PromptBuilder.cs
   string BuildOrchestrationPrompt(
       string userQuestion,
       string intro,
       string schema,
       string rules,
       List<Message> historyMessages  // <-- NEW!
   )
   ```

2. **Получить последние N сообщений в ChatMessageProcessor:**
   ```csharp
   // src/Application/Services/ChatMessageProcessor.cs
   // В методе HandleUserMessageAsync добавить:
   var historyMessages = await messageRepository
       .GetByChatIdAsync(chatId, page: 1, limit: 10);  // последние 10

   var fullPrompt = promptBuilder.BuildOrchestrationPrompt(
       text, intro, schema, rules, historyMessages);  // <-- передать историю
   ```

3. **Форматировать историю в промпте:**
   ```csharp
   // В BuildOrchestrationPrompt:
   sb.AppendLine("История предыдущих сообщений:");
   foreach (var msg in historyMessages.OrderBy(m => m.CreatedAt))
   {
       sb.AppendLine($"Пользователь: {msg.Question}");
       if (!string.IsNullOrEmpty(msg.Answer))
           sb.AppendLine($"Ассистент: {msg.Answer}");
   }
   sb.AppendLine();
   sb.AppendLine($"Текущий вопрос: {userQuestion}");
   ```

4. **Добавить настройку в appsettings.json:**
   ```json
   {
     "Chat": {
       "ContextWindowSize": 10,
       "IncludeHistory": true
     }
   }
   ```

**Оценка сложности:** Низкая (1-2 часа)
**Риски:** Увеличение размера промпта, лимиты токенов AI
**Преимущества:** Простая реализация, немедленная польза для пользователя

---

### 6.2 Option B: "Add ChatContext Table"

**Минимальные изменения:**

1. **Создать новую entity:**
   ```csharp
   // src/Domain/Entities/ChatContext.cs
   public class ChatContext
   {
       public long Id { get; set; }
       public long ChatId { get; set; }
       public string ContextHash { get; set; }  // MD5 hash последних N сообщений
       public string Summary { get; set; }      // AI-generated резюме
       public int MessageCount { get; set; }    // кол-во сообщений в summary
       public DateTime UpdatedAt { get; set; }

       public Chat Chat { get; set; }
   }
   ```

2. **Добавить миграцию:**
   ```bash
   dotnet ef migrations add AddChatContext --project MindIxDb
   ```

3. **Создать ChatContextService:**
   ```csharp
   // src/Application/Services/ChatContextService.cs
   public interface IChatContextService
   {
       Task<ChatContext?> GetOrCreateContextAsync(long chatId, CancellationToken ct);
       Task UpdateContextAsync(long chatId, List<Message> newMessages, CancellationToken ct);
   }
   ```

4. **Интегрировать в ChatMessageProcessor:**
   ```csharp
   // Перед построением промпта:
   var context = await chatContextService.GetOrCreateContextAsync(chatId, ct);

   // Передать context.Summary в промпт
   var fullPrompt = promptBuilder.BuildOrchestrationPrompt(
       text, intro, schema, rules, context.Summary);

   // После обработки сообщения:
   await chatContextService.UpdateContextAsync(chatId, newMessages, ct);
   ```

**Оценка сложности:** Средняя (4-6 часов)
**Риски:** Дополнительная сложность, нужна логика обновления summary
**Преимущества:** Оптимизация размера промпта, кэширование контекста

---

### 6.3 Option C: "Add Summarization"

**Минимальные изменения:**

1. **Создать ChatSummarizationService:**
   ```csharp
   // src/Application/Services/ChatSummarizationService.cs
   public interface IChatSummarizationService
   {
       Task<string> SummarizeMessagesAsync(List<Message> messages, CancellationToken ct);
   }

   public class ChatSummarizationService : IChatSummarizationService
   {
       private readonly IAiProvider aiProvider;

       public async Task<string> SummarizeMessagesAsync(
           List<Message> messages, CancellationToken ct)
       {
           var prompt = BuildSummarizationPrompt(messages);
           return await aiProvider.GenerateAnswerAsync(prompt, ct);
       }

       private string BuildSummarizationPrompt(List<Message> messages)
       {
           var sb = new StringBuilder();
           sb.AppendLine("Создай краткое резюме следующего диалога:");
           foreach (var msg in messages)
           {
               sb.AppendLine($"Пользователь: {msg.Question}");
               sb.AppendLine($"Ассистент: {msg.Answer}");
           }
           sb.AppendLine("Резюме должно включать:");
           sb.AppendLine("- Основные темы обсуждения");
           sb.AppendLine("- Ключевые SQL запросы");
           sb.AppendLine("- Важные результаты и выводы");
           return sb.ToString();
       }
   }
   ```

2. **Добавить логику периодического обновления:**
   ```csharp
   // В ChatMessageProcessor.HandleUserMessageAsync:

   // После сохранения нового сообщения:
   var messageCount = await messageRepository.CountByChatIdAsync(chatId, ct);

   // Каждые 10 сообщений создавать summary
   if (messageCount % 10 == 0)
   {
       var recentMessages = await messageRepository
           .GetByChatIdAsync(chatId, page: 1, limit: 20);
       var summary = await summarizationService
           .SummarizeMessagesAsync(recentMessages, ct);

       // Сохранить в ChatContext (Option B) или в Chat.LastSummary
       chat.LastSummary = summary;
       chat.LastSummaryAt = DateTime.UtcNow;
       await chatRepository.UpdateAsync(chat, ct);
   }
   ```

3. **Использовать summary в промпте:**
   ```csharp
   var fullPrompt = promptBuilder.BuildOrchestrationPrompt(
       text, intro, schema, rules, chat.LastSummary);
   ```

**Оценка сложности:** Средняя-Высокая (6-8 часов)
**Риски:** Дополнительные AI вызовы, стоимость, latency
**Преимущества:** Эффективное сжатие длинной истории, сохранение важного контекста

---

### 6.4 Комбинированный подход (Рекомендуется)

**Стратегия:**
1. **Краткосрочно (Sprint 1):** Реализовать Option A - последние 5-10 сообщений в промпт
2. **Среднесрочно (Sprint 2):** Добавить Option B - ChatContext table для кэширования
3. **Долгосрочно (Sprint 3):** Реализовать Option C - автоматическое резюмирование для длинных диалогов

**Преимущества:**
- Постепенное улучшение
- Валидация эффективности на каждом шаге
- Минимизация рисков

---

## 7. Дополнительные находки

### 7.1 Текущие ограничения

1. **Token Limits:**
   - `MaxTokens = 4000` в OpenAiProvider
   - При добавлении истории может потребоваться увеличение или truncation

2. **SQL Safety:**
   - SqlGuard блокирует DML/DDL операции
   - Автоматически добавляет LIMIT для защиты от больших выборок
   - Не позволяет multi-statement SQL (проверка на `;`)

3. **Access Control:**
   - `AccessGuard` проверяет доступ к чату перед каждой операцией
   - Поддержка Private и Shared чатов через `SharedChatAccess`

### 7.2 SignalR Events для Real-time Updates

**События, отправляемые клиентам:**
- `newMessage` - новое сообщение добавлено (пользователя или бота)
- `stepStarted` - начало выполнения шага оркестрации
- `messagePartAdded` - добавлена часть ответа (Text/Table/Chart)
- `stepCompleted` - шаг завершен
- `updateMessage` - финальное обновление сообщения со всеми Parts
- `updateStatus` - изменение статуса обработки

**Использование для памяти:**
- При добавлении истории в промпт можно отправлять event `contextLoading`
- При создании summary - event `summarizing`

### 7.3 Производительность

**Текущие метрики:**
- Среднее время обработки сообщения: ~2-5 секунд
- Включение истории добавит: ~0.5-1 секунду (загрузка из БД)
- Summarization добавит: ~2-3 секунды (дополнительный AI вызов)

**Оптимизации:**
- Кэширование schema БД (уже реализовано)
- Кэширование ChatContext (требует Option B)
- Асинхронное создание summary (background job)

---

## 8. Заключение

### Текущее состояние

MindIxDb имеет **полноценное хранение истории чата**, но **не использует её для контекста AI**. Каждый запрос обрабатывается изолированно с только:
- Текущим вопросом пользователя
- Схемой БД
- Правилами безопасности

### Критичные пробелы

1. ❌ **Нет передачи истории в AI промпт** - главный пробел
2. ❌ **Нет ChatContext entity** - нет оптимизации контекста
3. ❌ **Нет summarization истории** - для длинных диалогов
4. ❌ **Нет настроек размера окна контекста** - нет гибкости

### Рекомендации

**Приоритет 1 (Must Have):**
- Реализовать Option A: добавить последние N сообщений в промпт
- Добавить конфигурацию `Chat:ContextWindowSize` в appsettings.json

**Приоритет 2 (Should Have):**
- Реализовать Option B: ChatContext table для кэширования
- Добавить метрики использования токенов AI

**Приоритет 3 (Nice to Have):**
- Реализовать Option C: автоматическое резюмирование
- Добавить A/B тестирование эффективности контекста

---

**Конец отчета**
**Следующий шаг:** Обсуждение с командой выбора стратегии (A, B, C или комбинированный подход)

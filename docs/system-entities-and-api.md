# System Entities and API Reference

> Полный справочник сущностей, перечислений, REST API, SignalR-событий и форматов данных.
> Документ предназначен для фронтенд-разработчиков.

---

## 1. Domain-сущности (Entity)

### 1.1 Chat

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `long` | Внутренний PK (фронтенд получает **HashId-строку**) |
| `ProjectId` | `long` | FK → Project |
| `OwnerId` | `Guid` | FK → User (создатель чата) |
| `Name` | `string` | Название чата (авто: `"Чат — {project.Name} — {date}"`) |
| `AccessType` | `ChatAccessType` | Приватность чата |
| `DatabaseId` | `long?` | FK → Database (может быть `null` при создании) |
| `CreatedAt` | `DateTime` | UTC время создания |
| `Messages` | `List<Message>` | Навигация |
| `SharedWith` | `List<SharedChatAccess>` | Навигация |

### 1.2 Message

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK сообщения |
| `ChatId` | `long` | FK → Chat |
| `SenderId` | `Guid` | FK → User. Бот определяется сравнением с `System:BotUserId` |
| `Question` | `string?` | Текст вопроса (заполнен у user-сообщений) |
| `Answer` | `string?` | Финальный текстовый ответ бота |
| `AiAnswer` | `string?` | Сырой JSON-ответ AI (план шагов) |
| `Query` | `string?` | Legacy-поле (SQL-запрос) |
| `Explanation` | `string?` | Legacy-поле (объяснение) |
| `TableData` | `string?` | Legacy-поле (табличные данные) |
| `Status` | `MessageStatus` | Текущий статус обработки |
| `ErrorMessage` | `string?` | Сообщение об ошибке (при `Status=Failed`) |
| `CreatedAt` | `DateTime` | UTC время создания |
| `Steps` | `ICollection<MessageStep>` | Шаги выполнения (только у бот-сообщений) |
| `Parts` | `ICollection<MessagePart>` | Части ответа (Text, Table, Chart, Error) |

> **Как определить отправителя:** сравнить `SenderId` с `botUserId` из конфигурации. Если `SenderId == botUserId` — это бот. Иначе — пользователь.

### 1.3 MessageStep

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK |
| `MessageId` | `Guid` | FK → Message |
| `StepId` | `string` | Идентификатор шага из AI-плана (напр. `"step1"`, `"sql_query"`) |
| `Type` | `string` | Тип шага: `"ExecuteSql"`, `"BuildChart"`, `"Explain"`, `"Summarize"`, `"Answer"` |
| `ArgsJson` | `string?` | JSON аргументов шага (из AI-плана) |
| `OutputJson` | `string?` | JSON результата выполнения (сериализованный `StepResult`) |
| `Status` | `string` | `"Pending"` → `"Running"` → `"Success"` / `"Failed"` |
| `StartedAt` | `DateTime` | Время начала выполнения |
| `FinishedAt` | `DateTime?` | Время завершения (`null` пока выполняется) |
| `Error` | `string?` | Сообщение об ошибке (при `Status="Failed"`) |

### 1.4 MessagePart

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK |
| `MessageId` | `Guid` | FK → Message |
| `Order` | `int` | Порядковый номер (1, 2, 3...) |
| `Type` | `string` | Тип части: `"Text"`, `"Table"`, `"Chart"`, `"Error"` |
| `PayloadJson` | `string` | JSON-содержимое (формат зависит от `Type`, см. раздел 6) |
| `CreatedAt` | `DateTime` | UTC время создания |

### 1.5 TableResult

Хранит полные данные SQL-результатов для отложенной загрузки.

| Поле | Тип | Описание |
|------|-----|----------|
| `Id` | `Guid` | PK (используется как `resultId` в Table-part) |
| `MessageId` | `Guid` | FK → Message |
| `ChatId` | `long` | Для проверки доступа |
| `ProjectId` | `long` | Контекст проекта |
| `DatabaseId` | `long` | Контекст БД |
| `StepId` | `string` | Связь с шагом оркестрации |
| `ColumnsJson` | `string` | `[{"name":"col1","type":"Int32"}, ...]` |
| `RowsJson` | `string` | `[["val1",123], ["val2",456], ...]` |
| `RowCount` | `int` | Общее количество строк |
| `Truncated` | `bool` | Были ли данные обрезаны LIMIT-ом |
| `CreatedAt` | `DateTime` | UTC |
| `ExpiresAt` | `DateTime?` | TTL (по умолчанию +7 дней) |

### 1.6 ChatSummary (Legacy)

| Поле | Тип | Описание |
|------|-----|----------|
| `ChatId` | `long` | PK + FK → Chat |
| `SummaryText` | `string` | Текстовое резюме диалога |
| `UpToMessageCreatedAtUtc` | `DateTime?` | До какого сообщения актуально |
| `UpdatedAtUtc` | `DateTime` | Когда обновлено |

> **Deprecated.** Заменяется на `StructuredChatContext`. Миграция происходит автоматически при первом обращении.

### 1.7 StructuredChatContext (New)

| Поле | Тип | Описание |
|------|-----|----------|
| `ChatId` | `long` | PK + FK → Chat |
| `CurrentTopic` | `string?` | Текущая тема диалога |
| `ActiveFiltersJson` | `string?` | JSON активных фильтров: `{"period":"2024-Q1","region":"US"}` |
| `LastSuccessfulSql` | `string?` | Последний успешный SQL-запрос |
| `KeyFindingsJson` | `string?` | JSON массив ключевых находок |
| `SuggestionsJson` | `string?` | JSON массив предложений для follow-up вопросов |
| `ActionHistoryJson` | `string?` | JSON массив истории действий (макс. 20) |
| `SummaryText` | `string` | Общее резюме (мигрируется из ChatSummary) |
| `UpToMessageCreatedAtUtc` | `DateTime?` | До какого сообщения актуально |
| `UpdatedAtUtc` | `DateTime` | Когда обновлено |

### 1.8 SharedChatAccess

| Поле | Тип | Описание |
|------|-----|----------|
| `ChatId` | `long` | FK → Chat (часть составного PK) |
| `UserId` | `Guid` | FK → User (часть составного PK) |
| `Role` | `ChatRole` | Роль пользователя в чате |

---

## 2. Перечисления (Enums)

### MessageStatus

| Значение | Int | Описание |
|----------|-----|----------|
| `Pending` | 0 | Создано, ответа ещё нет |
| `Answering` | 1 | Отправлено в AI, обработка |
| `Success` | 2 | Ответ успешно получен |
| `Failed` | 3 | Ошибка при генерации |

### ChatAccessType

| Значение | Int | Описание |
|----------|-----|----------|
| `Private` | 1 | Только владелец |
| `Shared` | 2 | Владелец + приглашённые (SharedChatAccess) |
| `Public` | 3 | Доступен всем в организации |

### ChatRole

> Это роль в `SharedChatAccess`, **НЕ** роль отправителя сообщения.

| Значение | Int | Описание |
|----------|-----|----------|
| `Viewer` | 0 | Только чтение |
| `Editor` | 1 | Чтение и отправка сообщений |

### MessagePartType

| Значение | Int | Описание |
|----------|-----|----------|
| `Text` | 1 | Текстовый блок (объяснение, ответ, заметки) |
| `Table` | 2 | Таблица с данными SQL-результата |
| `Chart` | 3 | ECharts-спецификация графика |
| `Error` | 4 | Сообщение об ошибке шага |

### DatabaseType

| Значение | Int | Описание |
|----------|-----|----------|
| `PostgreSql` | 1 | PostgreSQL |
| `MySql` | 2 | MySQL |
| `Mssql` | 3 | Microsoft SQL Server |

### AiModel

| Значение | Описание |
|----------|----------|
| `Gpt35Turbo` | GPT-3.5 Turbo |
| `Gpt4` | GPT-4 |
| `Gpt41` | GPT-4.1 |
| `Gpt41Mini` | GPT-4.1 Mini (используется по умолчанию) |
| `DeepSeekChat` | DeepSeek Chat |
| `GeminiPro` | Gemini Pro |

### EdgeCaseSeverity (internal)

| Значение | Описание |
|----------|----------|
| `Info` | Информационное |
| `Warning` | Предупреждение |
| `Error` | Ошибка, блокирующая выполнение |

---

## 3. REST API Endpoints

> Все эндпоинты требуют JWT-авторизации (`Authorization: Bearer <token>`).
> Все публичные ID — HashId-строки (не `long`).

### 3.1 POST `/api/chat`

**Создать чат.**

Request body:
```json
{
  "projectId": "Kx7mZp",
  "databaseId": "Qr9nYw"   // optional, может быть null
}
```

Response `200`:
```json
{
  "chatId": "Ab3kLm"
}
```

### 3.2 GET `/api/chat/{chatId}`

**Получить чат по ID.**

Response `200` — `ChatResDto`:
```json
{
  "id": "Ab3kLm",
  "projectId": "Kx7mZp",
  "organizationId": "Nw5rTq",
  "databaseId": "Qr9nYw",
  "name": "Чат — MyProject — 07.02.2026",
  "accessType": 1,
  "createdAt": "2026-02-07T10:30:00Z"
}
```

### 3.3 GET `/api/chat/{chatId}/messages?page=1&limit=20`

**Получить сообщения чата (пагинация).**

Response `200` — `PagedResult<MessageResDto>`:
```json
{
  "items": [
    {
      "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "senderId": "7a1b2c3d-4e5f-6789-abcd-ef0123456789",
      "question": "Покажи выручку за январь",
      "answer": "Выручка за январь составила 1.2M...",
      "aiAnswer": null,
      "query": null,
      "explanation": null,
      "tableData": null,
      "createdAt": "2026-02-07T10:31:00Z",
      "status": 2,
      "errorMessage": null,
      "parts": [
        {
          "id": "a1b2c3d4-e5f6-7890-abcd-ef0123456789",
          "messageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
          "order": 1,
          "type": "Table",
          "payloadJson": "{...}",
          "createdAt": "2026-02-07T10:31:05Z"
        }
      ]
    }
  ],
  "total": 42,
  "page": 1,
  "limit": 20
}
```

> Сообщения отсортированы по `CreatedAt` **убыванию** (новые первыми).

### 3.4 GET `/api/chat/my?page=1&limit=20`

**Получить чаты текущего пользователя.**

Response `200` — `List<UserChatListItemResDto>`:
```json
[
  {
    "id": "Ab3kLm",
    "name": "Чат — MyProject — 07.02.2026",
    "accessType": 1,
    "createdAt": "2026-02-07T10:30:00Z",
    "databaseId": "Qr9nYw",
    "organizationId": "Nw5rTq",
    "organizationName": "My Org",
    "projectId": "Kx7mZp",
    "projectName": "MyProject"
  }
]
```

### 3.5 GET `/api/chat/by-organization/{orgId}?page=1&limit=20&projectId=...&databaseId=...`

**Получить чаты организации с фильтрацией.**

Query params:
- `page` (default: 1)
- `limit` (default: 20)
- `projectId` — опциональный HashId фильтр по проекту
- `databaseId` — опциональный HashId фильтр по БД

Response `200` — аналогичен `GET /my`.

### 3.6 POST `/api/chat/{chatId}/messages`

**Создать сообщение через REST (альтернатива SignalR).**

Request body:
```json
{
  "question": "Покажи выручку за январь"
}
```

Response `200` — `MessageResDto` (начальное сообщение, обработка AI запускается асинхронно).

---

## 4. SignalR Hub

### Подключение

```
URL: /hubs/chat
Transport: WebSocket (предпочтительно), ServerSentEvents, LongPolling
Auth: JWT Bearer token (передаётся через query string: ?access_token=<jwt>)
```

### 4.1 Client → Server методы

#### `JoinChatGroup(hashChatId: string)`

Подписаться на события чата. Необходимо вызвать перед отправкой сообщений.

```typescript
connection.invoke("JoinChatGroup", "Ab3kLm");
```

#### `LeaveChatGroup(chatId: number)`

Отписаться от событий чата.

> **Внимание:** принимает `long chatId` (числовой), а НЕ HashId-строку.

```typescript
connection.invoke("LeaveChatGroup", 12345);
```

#### `SendMessage(hashChatId: string, text: string)`

Отправить сообщение в чат. Запускает полный 6-фазный цикл обработки.

```typescript
connection.invoke("SendMessage", "Ab3kLm", "Покажи выручку за январь");
```

### 4.2 Server → Client события

Все события отправляются в группу `"chat_" + chatId` (числовой внутренний ID).

#### `newMessage`

Новое сообщение создано (и user, и bot).

```json
{
  "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "chatId": 12345,
  "senderId": "7a1b2c3d-4e5f-6789-abcd-ef0123456789",
  "question": "Покажи выручку за январь",
  "answer": null,
  "status": "Success",
  "error": null,
  "createdAt": "2026-02-07T10:31:00Z"
}
```

> Для бот-сообщения первый `newMessage` приходит со `status: "Answering"` и `answer: null`. Далее следуют события обработки, и в конце — `updateMessage` с полным ответом.

#### `updateStatus`

Смена фазы обработки бот-сообщения.

```json
{
  "messageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "status": "analyzing",
  "detail": "Analyzing intent...",
  "updatedAt": "2026-02-07T10:31:01Z"
}
```

**Возможные значения `status`:**

| Status | Фаза | Detail |
|--------|-------|--------|
| `"analyzing"` | 1 — Анализ намерения | `"Analyzing intent..."` |
| `"preflight"` | 2 — Предварительные проверки | `"Running pre-flight checks..."` |
| `"planning"` | 3 — Построение плана | `"Building execution plan..."` |
| `"executing"` | 4 — Начало выполнения | `"Executing plan..."` |
| `"running:ExecuteSql"` | 4 — Выполнение SQL | `"step {stepId} started"` |
| `"running:BuildChart"` | 4 — Построение графика | `"step {stepId} started"` |
| `"running:Explain"` | 4 — Объяснение | `"step {stepId} started"` |
| `"running:Summarize"` | 4 — Подведение итогов | `"step {stepId} started"` |
| `"running:Answer"` | 4 — Ответ | `"step {stepId} started"` |

#### `stepStarted`

Начало выполнения конкретного шага.

```json
{
  "id": "a1b2c3d4-e5f6-7890-abcd-ef0123456789",
  "stepId": "step1",
  "type": "ExecuteSql",
  "argsJson": "{\"sql\":\"SELECT ...\",\"databaseId\":12345}",
  "outputJson": null,
  "status": "Running",
  "startedAt": "2026-02-07T10:31:02Z",
  "finishedAt": null,
  "error": null
}
```

#### `messagePartAdded`

Новая часть ответа добавлена к сообщению.

```json
{
  "id": "b2c3d4e5-f6a7-8901-bcde-f01234567890",
  "messageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "order": 1,
  "type": "Table",
  "payloadJson": "{...}",
  "createdAt": "2026-02-07T10:31:05Z"
}
```

> `payloadJson` — строка с вложенным JSON. Формат зависит от `type` (см. раздел 6).

#### `stepCompleted`

Шаг выполнения завершён.

```json
{
  "messageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "stepId": "step1",
  "type": "ExecuteSql",
  "status": "Success"
}
```

> `status` — `"Success"` или `"Failed"`.

#### `updateMessage`

Финальное обновление сообщения с полными данными. Отправляется **после завершения всех фаз**.

```json
{
  "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "senderId": "bot-user-guid-here",
  "question": "",
  "answer": "Выручка за январь составила 1.2M...",
  "aiAnswer": "{\"steps\":[...]}",
  "query": null,
  "explanation": null,
  "tableData": null,
  "createdAt": "2026-02-07T10:31:00Z",
  "status": 2,
  "errorMessage": null,
  "parts": [
    {
      "id": "b2c3d4e5-f6a7-8901-bcde-f01234567890",
      "messageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "order": 1,
      "type": "Table",
      "payloadJson": "{...}",
      "createdAt": "2026-02-07T10:31:05Z"
    },
    {
      "id": "c3d4e5f6-a7b8-9012-cdef-012345678901",
      "messageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "order": 2,
      "type": "Text",
      "payloadJson": "{\"stepId\":\"step2\",\"text\":\"Анализ показал...\"}",
      "createdAt": "2026-02-07T10:31:07Z"
    }
  ]
}
```

> **Status в `updateMessage`:** числовое значение enum `MessageStatus` (0-3), НЕ строка.

---

## 5. Типы шагов (Step Types)

### 5.1 ExecuteSql

Выполняет SELECT-запрос к подключённой БД пользователя.

**Args (из AI-плана):**
```json
{
  "sql": "SELECT month, revenue FROM sales WHERE year = 2025 LIMIT 200",
  "databaseId": 12345
}
```

**Результат:** `MessagePart` типа `"Table"`.

**Защита (SqlGuard):**
- Только `SELECT` / `WITH` запросы
- Блокирует DML/DDL (`UPDATE`, `DELETE`, `INSERT`, `ALTER`, `DROP`, и т.д.)
- Блокирует multi-statement (точка с запятой)
- Автоматически добавляет `LIMIT` если отсутствует
- Таймаут: 30 секунд

### 5.2 BuildChart

Генерирует ECharts-спецификацию на основе данных предыдущего SQL-шага.

**Args:**
```json
{
  "sourceStepId": "step1",
  "chartType": "bar"
}
```

**Результат:** `MessagePart` типа `"Chart"`. Может также добавить `"Text"` part с описанием.

### 5.3 Explain

AI объясняет результаты предыдущего шага.

**Args:**
```json
{
  "sourceStepId": "step1",
  "question": "Объясни тренд выручки"
}
```

**Результат:** `MessagePart` типа `"Text"`.

### 5.4 Summarize

AI подводит итоги нескольких шагов.

**Args:**
```json
{
  "use": ["step1", "step2", "step3"]
}
```

**Результат:** `MessagePart` типа `"Text"`.

### 5.5 Answer

Прямой текстовый ответ (без вызова AI/SQL).

**Args:**
```json
{
  "text": "Доброе утро! Чем могу помочь?"
}
```

**Результат:** `MessagePart` типа `"Text"`.

---

## 6. Форматы PayloadJson по типу MessagePart

### 6.1 Type = "Text"

```json
{
  "stepId": "step2",
  "text": "Анализ показал рост выручки на 15% по сравнению с предыдущим кварталом."
}
```

**Специальные stepId:**
- `"clarification"` — вопрос уточнения (Phase 1)
- `"preflight"` — блокирующая ошибка (Phase 2)
- `"preflight-warnings"` — предупреждения (Phase 2)
- `"{stepId}-notes"` — заметки от checkpoint-валидации (Phase 4)
- `"suggestions"` — предложения follow-up вопросов (Phase 6)

### 6.2 Type = "Table"

```json
{
  "stepId": "step1",
  "title": "Result (step1)",
  "columns": [
    { "name": "month", "type": "String" },
    { "name": "revenue", "type": "Decimal" },
    { "name": "orders", "type": "Int32" }
  ],
  "tableRef": {
    "resultId": "d4e5f6a7-b8c9-0123-def0-123456789012",
    "preview": [
      ["January", 1200000, 450],
      ["February", 1100000, 420],
      ["March", 1350000, 510]
    ],
    "previewLimit": 30,
    "rowCount": 12,
    "truncated": false
  }
}
```

| Поле | Описание |
|------|----------|
| `columns` | Массив `{name, type}` — метаданные столбцов |
| `tableRef.resultId` | `Guid` для загрузки полных данных из `TableResult` |
| `tableRef.preview` | Первые N строк (массив массивов) |
| `tableRef.previewLimit` | Максимум строк в preview (по умолчанию 30) |
| `tableRef.rowCount` | Общее количество строк |
| `tableRef.truncated` | Были ли данные обрезаны SQL LIMIT-ом |

> Если `resultId === null` — данные не были сохранены в TableResult (fallback-режим).

### 6.3 Type = "Chart"

```json
{
  "stepId": "step2",
  "title": "Chart (step2)",
  "spec": {
    "xAxis": { "type": "category", "data": ["Jan", "Feb", "Mar"] },
    "yAxis": { "type": "value" },
    "series": [
      {
        "data": [1200000, 1100000, 1350000],
        "type": "bar"
      }
    ]
  }
}
```

| Поле | Описание |
|------|----------|
| `spec` | **Объект** (не строка!) — спецификация ECharts option. Передать напрямую в `echarts.setOption(spec)` |

> `spec` — это **объект**, а не JSON-строка внутри JSON. Он уже десериализован.

### 6.4 Type = "Error"

```json
{
  "stepId": "step1",
  "message": "42P01: relation \"nonexistent_table\" does not exist"
}
```

---

## 7. Типичная хронология событий

### 7.1 Успешный запрос (полный цикл)

```
[Client]  → SendMessage("Ab3kLm", "Покажи выручку за январь")

[Server]  → newMessage       { senderId: user,  status: "Success",   question: "..." }
[Server]  → newMessage       { senderId: bot,   status: "Answering", answer: null }
[Server]  → updateStatus     { status: "analyzing",   detail: "Analyzing intent..." }
[Server]  → updateStatus     { status: "preflight",   detail: "Running pre-flight checks..." }
[Server]  → updateStatus     { status: "planning",    detail: "Building execution plan..." }
[Server]  → updateStatus     { status: "executing",   detail: "Executing plan..." }

// Step 1: SQL Query
[Server]  → updateStatus     { status: "running:ExecuteSql", detail: "step step1 started" }
[Server]  → stepStarted      { stepId: "step1", type: "ExecuteSql", status: "Running" }
[Server]  → messagePartAdded { type: "Table",  order: 1, payloadJson: "..." }
[Server]  → stepCompleted    { stepId: "step1", type: "ExecuteSql", status: "Success" }

// Step 2: Explain
[Server]  → updateStatus     { status: "running:Explain", detail: "step step2 started" }
[Server]  → stepStarted      { stepId: "step2", type: "Explain", status: "Running" }
[Server]  → messagePartAdded { type: "Text",   order: 2, payloadJson: "..." }
[Server]  → stepCompleted    { stepId: "step2", type: "Explain", status: "Success" }

// Step 3: Summarize
[Server]  → updateStatus     { status: "running:Summarize", detail: "step step3 started" }
[Server]  → stepStarted      { stepId: "step3", type: "Summarize", status: "Running" }
[Server]  → messagePartAdded { type: "Text",   order: 3, payloadJson: "..." }
[Server]  → stepCompleted    { stepId: "step3", type: "Summarize", status: "Success" }

// Suggestions (Phase 6)
[Server]  → messagePartAdded { type: "Text",   order: 4, payloadJson: "{\"stepId\":\"suggestions\",...}" }

// Final
[Server]  → updateMessage    { status: 2, answer: "...", parts: [...] }
```

### 7.2 Запрос с уточнением (Phase 1 early exit)

```
[Client]  → SendMessage("Ab3kLm", "Покажи данные")

[Server]  → newMessage       { senderId: user }
[Server]  → newMessage       { senderId: bot, status: "Answering" }
[Server]  → updateStatus     { status: "analyzing" }
[Server]  → messagePartAdded { type: "Text", payloadJson: "{\"stepId\":\"clarification\",\"text\":\"Мне нужно уточнить...\"}" }
[Server]  → updateMessage    { status: 2, answer: "Мне нужно уточнить..." }
```

### 7.3 Запрос с ошибкой шага (partial success)

```
[Client]  → SendMessage("Ab3kLm", "Покажи выручку и построй график")

[Server]  → newMessage       { senderId: bot, status: "Answering" }
[Server]  → updateStatus     { status: "analyzing" }
[Server]  → updateStatus     { status: "preflight" }
[Server]  → updateStatus     { status: "planning" }
[Server]  → updateStatus     { status: "executing" }

// Step 1: SQL — success
[Server]  → stepStarted      { stepId: "step1", type: "ExecuteSql" }
[Server]  → messagePartAdded { type: "Table", order: 1 }
[Server]  → stepCompleted    { stepId: "step1", status: "Success" }

// Step 2: Chart — failed
[Server]  → stepStarted      { stepId: "step2", type: "BuildChart" }
[Server]  → messagePartAdded { type: "Error", order: 2, payloadJson: "{\"stepId\":\"step2\",\"message\":\"...\"}" }
[Server]  → stepCompleted    { stepId: "step2", status: "Failed" }

// Step 3: Summarize — depends on step2, skipped
[Server]  → messagePartAdded { type: "Text", order: 3, payloadJson: "{\"stepId\":\"step3\",\"text\":\"Шаг step3 (Summarize) пропущен...\"}" }

// Final — partial success, status = Success
[Server]  → updateMessage    { status: 2, parts: [...] }
```

### 7.4 Запрос с блокирующей ошибкой (Phase 2 early exit)

```
[Server]  → newMessage       { senderId: bot, status: "Answering" }
[Server]  → updateStatus     { status: "analyzing" }
[Server]  → updateStatus     { status: "preflight" }
[Server]  → messagePartAdded { type: "Text", payloadJson: "{\"stepId\":\"preflight\",\"text\":\"Не могу выполнить...\"}" }
[Server]  → updateMessage    { status: 3, errorMessage: "..." }
```

---

## 8. Конфигурация и лимиты

| Параметр | Значение | Описание |
|----------|----------|----------|
| `TablePreviewLimit` | 30 | Макс. строк в `tableRef.preview` |
| `MaxStepsPerPlan` | 20 | Макс. шагов в одном плане выполнения |
| `SQL CommandTimeout` | 30 сек | Таймаут выполнения SQL-запроса |
| `TableResult.ExpiresAt` | +7 дней | TTL полных табличных данных |
| `MaxActionHistory` | 20 | Макс. записей в истории действий контекста |
| `MaxKeyFindings` | 10 | Макс. ключевых находок в контексте |
| `DefaultRowLimit` | 200 | LIMIT по умолчанию для SQL-запросов |
| `NeedsClarification` | `Confidence < 0.7 && Ambiguities.Count > 0` | Порог запроса уточнения |
| Пагинация (по умолчанию) | `page=1, limit=20` | Для REST-эндпоинтов сообщений и чатов |

---

## 9. Структуры данных (TypeScript-типы для фронтенда)

```typescript
// === Enums ===

enum MessageStatus {
  Pending = 0,
  Answering = 1,
  Success = 2,
  Failed = 3,
}

enum ChatAccessType {
  Private = 1,
  Shared = 2,
  Public = 3,
}

enum ChatRole {
  Viewer = 0,
  Editor = 1,
}

// === DTOs ===

interface ChatResDto {
  id: string;           // HashId
  projectId: string;    // HashId
  organizationId: string; // HashId
  databaseId: string | null;  // HashId
  name: string;
  accessType: ChatAccessType;
  createdAt: string;    // ISO 8601
}

interface UserChatListItemResDto {
  id: string;
  name: string;
  accessType: ChatAccessType;
  createdAt: string;
  databaseId: string | null;
  organizationId: string;
  organizationName: string;
  projectId: string;
  projectName: string;
}

interface MessageResDto {
  id: string;           // Guid
  senderId: string | null; // Guid
  question: string;
  answer: string | null;
  aiAnswer: string | null;
  query: string | null;
  explanation: string | null;
  tableData: string | null;
  createdAt: string;    // ISO 8601
  status: MessageStatus;
  errorMessage: string | null;
  parts: MessagePartResDto[];
}

interface MessagePartResDto {
  id: string;           // Guid
  messageId: string;    // Guid
  order: number;
  type: "Text" | "Table" | "Chart" | "Error";
  payloadJson: string;  // JSON-строка, парсить по type
  createdAt: string;
}

interface MessageStepDto {
  id: string;           // Guid
  stepId: string;
  type: "ExecuteSql" | "BuildChart" | "Explain" | "Summarize" | "Answer";
  argsJson: string | null;
  outputJson: string | null;
  status: "Pending" | "Running" | "Success" | "Failed";
  startedAt: string;
  finishedAt: string | null;
  error: string | null;
}

interface UpdateStatusDto {
  messageId: string;    // Guid
  status: string;       // "analyzing" | "preflight" | "planning" | "executing" | "running:*"
  detail: string | null;
  updatedAt: string | null;
}

interface PagedResult<T> {
  items: T[];
  total: number;
  page: number;
  limit: number;
}

// === MessagePart Payloads ===

interface TextPayload {
  stepId: string;
  text: string;
}

interface TablePayload {
  stepId: string;
  title: string;
  columns: Array<{ name: string; type: string }>;
  tableRef: {
    resultId: string | null;  // Guid
    preview: any[][];
    previewLimit: number;
    rowCount: number;
    truncated: boolean;
  };
}

interface ChartPayload {
  stepId: string;
  title: string;
  spec: EChartsOption;  // Объект ECharts option
}

interface ErrorPayload {
  stepId: string;
  message: string;
}

// === SignalR Events (server → client) ===

interface NewMessageEvent {
  id: string;
  chatId: number;       // внутренний long ID
  senderId: string;
  question: string | null;
  answer: string | null;
  status: string;       // строковое представление enum
  error: string | null;
  createdAt: string;
}
```

---

## 10. ID и кодирование

### HashId

Все публичные ID (`chatId`, `projectId`, `organizationId`, `databaseId`) кодируются через **Hashids.net** для предотвращения перебора.

| Контекст | Формат | Пример |
|----------|--------|--------|
| REST URL / Request / Response | HashId-строка | `"Ab3kLm"` |
| SignalR `JoinChatGroup` | HashId-строка | `"Ab3kLm"` |
| SignalR `LeaveChatGroup` | `long` (числовой!) | `12345` |
| SignalR события (chatId в payload) | `long` (числовой) | `12345` |
| Message.Id, MessagePart.Id | `Guid` (строка) | `"3fa85f64-..."` |
| User.Id, SenderId | `Guid` (строка) | `"7a1b2c3d-..."` |

> **Важно:** `LeaveChatGroup` принимает **числовой** chatId, а не HashId. Это несоответствие с `JoinChatGroup`.

### Как определить бота

Бот-сообщения определяются через `SenderId`:
```typescript
const isBotMessage = message.senderId === BOT_USER_ID;
```

Где `BOT_USER_ID` — значение из конфигурации `System:BotUserId`. Фронтенд должен получить это значение через отдельный API-вызов или конфигурацию.

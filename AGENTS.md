# MindIxDb Agents

## Purpose
- Explain how the MindIxDb chat agent orchestrates LLM calls and data tools.
- Capture the contracts (plans, steps, events, config) needed to run or extend the agent safely.

## Project Layout (agent-related)
```
MindIxDb/
├─ Program.cs                       # API setup, DI, SignalR, middleware, bot seeding
├─ appsettings*.json                # API keys, bot user id, JWT, DB connection
└─ src/
   ├─ Api/
   │  ├─ Controllers/
   │  │  ├─ ChatsController.cs      # REST: create chat, list messages, create placeholder message
   │  │  ├─ ProjectsController.cs   # REST for projects
   │  │  ├─ ProjectDatabasesController.cs # Attach DBs to projects
   │  │  ├─ OrganizationsController.cs # Org CRUD/membership
   │  │  └─ AuthController.cs       # Auth endpoints
   │  ├─ Hubs/ChatHub.cs            # SignalR entrypoint for chat messages
   │  ├─ Middlewares/               # API middleware + filters
   │  │  ├─ ExceptionHandlingMiddleware.cs
   │  │  └─ ModelValidationFilter.cs
   │  └─ Extensions/
   │     ├─ ServiceCollectionExtensions.cs # DI wiring for handlers/providers
   │     ├─ AiModelExtensions.cs    # Model→provider mapping
   │     └─ SwaggerServiceExtensions.cs # Swagger setup
   ├─ Application/
   │  ├─ Orchestration/StepModels.cs # Step/Result/Context/IActionHandler contracts
   │  ├─ Actions/                   # Step executors
   │  │  ├─ ExecuteSqlHandler.cs
   │  │  ├─ BuildChartHandler.cs
   │  │  ├─ ExplainHandler.cs
   │  │  ├─ SummarizeHandler.cs
   │  │  └─ AnswerHandler.cs
   │  ├─ DTOs/Message/              # Message + MessagePart + Step DTOs
   │  ├─ Mappings/                  # AutoMapper profiles
   │  ├─ Services/
   │  │  ├─ ChatMessageProcessor.cs # Main orchestration loop + SignalR emits
   │  │  ├─ PromptBuilder.cs        # Prompt for orchestration JSON plan
   │  │  ├─ ChatService.cs          # Chat create logic (hash ids)
   │  │  ├─ MessageService.cs       # Paging and placeholder REST message creation
   │  │  └─ DatabaseService.cs      # DB metadata/schema fetch for prompts
   │  └─ Interfaces/                # IPromptBuilder, ISqlExecutor, etc.
   ├─ Domain/
   │  ├─ Entities/                  # Message, MessageStep, MessagePart, TableResult, Chat, etc.
   │  └─ Enums/                     # AiModel, MessageStatus, etc.
   ├─ Infrastructure/
   │  ├─ AI/                        # AiProviderFactory + provider implementations
   │  ├─ DbContexts/                # EF Core contexts
   │  ├─ Repositories/              # Data access repositories
   │  ├─ Seed/                      # BotUserSeeder
   │  └─ SqlEngines/                # SqlExecutor + PostgresQueryEngine, builders, schema readers
   └─ Shared/
      ├─ Errors/                    # Shared error constants
      ├─ Exceptions/                # Shared exception types
      └─ Utils/SqlGuard.cs          # Safety gate for SELECT+LIMIT
```

## Runtime Execution Flow (SignalR-first)
- Entry point: SignalR `ChatHub.SendMessage(hashChatId, text)` decodes the chat id and calls `IChatMessageProcessor`.
- `ChatMessageProcessor.HandleUserMessageAsync`:
  1. Saves the user message (`Message.Status = Success`) and emits `newMessage`.
  2. Creates a bot message (`Message.Status = Answering`), persists it, emits `newMessage`.
  3. Builds orchestration prompt: intro + schema + rules, then calls the LLM.
  4. Parses JSON plan, executes steps in order, persists `MessageStep` rows, emits step events and message parts.
  5. Sets `Message.Answer` from `Summarize` or last textual result; marks `Message.Status` Success or Failed.
  6. Emits `updateMessage` with the full message + parts.
- REST `POST /api/chat/{chatId}/messages` only stores a placeholder message; it does **not** invoke the LLM pipeline.

## SignalR Events (chat_{chatId} group)
- `newMessage`: emitted for both user and bot messages.
- `updateMessage`: emitted after bot processing, includes message + parts.
- `updateStatus`: emitted before each step starts, e.g. status `running:{step.Type}` + detail.
- `stepStarted`: emitted after persisting `MessageStep` with status `Running`.
- `stepCompleted`: emitted on successful step completion (messageId, stepId, type, status).
- `messagePartAdded`: emitted for each `MessagePart` appended to the bot message.

## Orchestration Lifecycle
1. **Prompting**: `PromptBuilder.BuildOrchestrationPrompt` creates a strict JSON-only plan request.
2. **Planning**: LLM returns JSON with `version` + `steps` array (no markdown fences).
3. **Execution**: Steps run sequentially; the handler is resolved by `IActionHandler.Type` (case-insensitive).
4. **Persistence**:
   - Each step creates a `MessageStep` row with `ArgsJson`, `Status = Running`.
   - Success updates `OutputJson` with serialized `StepResult` and `Status = Success`.
   - Failure updates `Status = Failed`, `Error` populated, and an `Error` message part is emitted.
5. **Rendering**: `EmitResultAsMessagePartAsync` converts `StepResult` into `MessagePart` payloads:
   - `ExecuteSql` → `Table` part with `tableRef` + preview + `TableResult` persisted.
   - `BuildChart` → `Chart` part (ECharts spec) and optional `Text` part.
   - `Explain`, `Summarize`, `Answer` → `Text` part.

## Step Handlers and Contracts
- **ExecuteSql** (`ExecuteSqlHandler`)
  - Args: `{ "sql": string, "rowLimit"?: number }`.
  - Enforces: `SqlGuard.EnsureSelectWithLimit` (single SELECT/WITH, no DML/DDL, no multi-statement, injects LIMIT if missing).
  - Returns `StepResult.Data` as JSON string `{ columns, rows, rowCount, truncated }`.
- **BuildChart** (`BuildChartHandler`)
  - Args: `{ "sourceStepId": string, "chartType"?: line|bar|pie|area, "encoding": { "x": string, "y": string[], "series"?: string }, "options"?: object }`.
  - Validates: source step exists, columns exist, encoding references valid column names.
  - Returns `StepResult.Data` as a chart spec object:
    - `{ library: "echarts", chartType, dataset: { columns, rows }, encoding, options }`.
- **Explain** (`ExplainHandler`)
  - Args: `{ "sourceStepId": string }`.
  - Produces a short explanation text using the LLM.
- **Summarize** (`SummarizeHandler`)
  - Args: `{ "use": string[] }` (optional; defaults to none).
  - Produces a consolidated answer using the LLM; used as final `Message.Answer` when present.
- **Answer** (`AnswerHandler`)
  - Args: `{ "question"?: string }`.
  - Produces a direct textual response using the LLM.

## Data Contracts and Persistence
- `OrchestrationContext`: `{ ProjectId, DatabaseId, UserId, DefaultRowLimit = 200, Results }`.
- `StepResult`: `{ StepId, Type, Text?, Data? }` persisted in `MessageStep.OutputJson`.
- `MessageStatus`: `Pending | Answering | Success | Failed`.
- `MessageStep.Status`: string values `Pending | Running | Success | Failed`.
- `MessagePart`: ordered fragments `{ Type, PayloadJson }` used by the UI.
  - `Table` payload: `{ stepId, title, columns, tableRef { resultId, preview, previewLimit, rowCount, truncated } }`.
  - `Chart` payload: `{ stepId, title, spec }`.
  - `Text` payload: `{ stepId, text }`.
  - `Error` payload: `{ stepId, message }`.
- `TableResult`: persisted with full `columns`/`rows` JSON, used for table previews and later fetches.

## LLM Contract (must not change)
- **JSON-only** response. No markdown fences or extra text.
- Plan schema:
  ```json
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
  ```
- Step ids must be unique and stable within a plan.
- SQL must be a single SELECT/WITH statement and must include LIMIT (guard enforces).

## Safety and Validation Invariants
- **No DML/DDL** execution: `SqlGuard` rejects UPDATE/DELETE/INSERT/ALTER/DROP/TRUNCATE/MERGE/COPY.
- **Single statement only**: `SqlGuard` rejects SQL containing extra statements after a semicolon.
- **Automatic LIMIT**: if the LLM omits LIMIT, `SqlGuard` injects it using `DefaultRowLimit`.
- **Schema fidelity**: prompt instructs the LLM to use only known tables/columns.
- **Chat database required**: orchestration fails if `Chat.DatabaseId` is null.

## Configuration and Secrets
- API keys: `OpenAI:ApiKey`, `Gemini:ApiKey`, `DeepSeek:ApiKey`.
- Bot identity: `System:BotUserId` (seeded by `BotUserSeeder` at startup).
- Model selection:
  - Orchestration and handlers currently **hardcode** `AiModel.Gpt41Mini`.
  - `System:Ai:Model` exists in config but is not used by the runtime pipeline.
- Database: `ConnectionStrings:Default` for the app DB.
- Target DB credentials stored base64 in `Databases.PasswordEncrypted` and decrypted via `IPasswordEncryptor`.

## Extending the Agent
- Add a new step:
  1. Implement `IActionHandler`.
  2. Register it in `ServiceCollectionExtensions`.
  3. Document the new `type` + args in `PromptBuilder.BuildOrchestrationPrompt`.
- If a step emits user-visible data, convert it into a `MessagePart` and emit `messagePartAdded`.
- Keep all safety rules intact; do **not** relax SQL guard checks or JSON-only constraints.

## Operational Notes
- Hub route: `/hubs/chat` (JWT access token may be passed via `access_token` query string).
- Failures during step execution set the bot message to `Failed`, persist the error, and emit an Error message part.
- `updateMessage` always includes the ordered `Parts` list for the client to render.

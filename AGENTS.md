# MindIxDb Agents

## Purpose
- Explain how the MindIxDb chat agent orchestrates LLM calls and tool use.
- Capture the contracts (plans, steps, events, config) needed to run or extend the agent safely.

## Project Layout (agent-related)
```
MindIxDb/
├─ Program.cs                       # API setup, DI, SignalR, middleware
├─ appsettings*.json                # OpenAI/Gemini/DeepSeek keys, bot user id
└─ src/
   ├─ Api/
   │  ├─ Controllers/
   │  │  ├─ ChatsController.cs      # REST for chat create/list messages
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
   │  │  ├─ ExplainHandler.cs
   │  │  ├─ SummarizeHandler.cs
   │  │  ├─ AnswerHandler.cs
   │  │  └─ BuildChartHandler.cs
   │  ├─ DTOs/                      # API/handler request/response DTOs
   │  ├─ Mappings/                  # AutoMapper profiles
   │  ├─ Services/
   │  │  ├─ ChatMessageProcessor.cs # Main orchestration loop
   │  │  ├─ PromptBuilder.cs        # Prompt for orchestration JSON plan
   │  │  ├─ ChatService.cs          # Chat create logic (hash ids)
   │  │  ├─ MessageService.cs       # Paging and creation via REST
   │  │  └─ DatabaseService.cs      # DB metadata/schema fetch for prompts
   │  └─ Interfaces/IPromptBuilder.cs
   ├─ Domain/                       # Entities/enums/value objects
   ├─ Infrastructure/
   │  ├─ AI/
   │  │  ├─ AiProviderFactory.cs
   │  │  ├─ AiProviderRequest.cs
   │  │  ├─ IAiProvider.cs
   │  │  ├─ OpenAiProvider.cs
   │  │  ├─ DeepSeekProvider.cs
   │  │  └─ GeminiProvider.cs
   │  ├─ DbContexts/                # EF Core contexts
   │  ├─ Repositories/              # Data access repositories
   │  ├─ Seed/                      # Database seeders (bot user, etc.)
   │  └─ SqlEngines/
   │     ├─ SqlExecutor.cs          # Resolves db and executes queries
   │     ├─ SqlExecutorFactory.cs
   │     ├─ PostgresExecutor.cs
   │     ├─ PostgresQueryEngine.cs
   │     ├─ PostgresSchemaReader.cs
   │     ├─ SchemaReaderFactory.cs
   │     ├─ PostgresConnectionStringBuilder.cs
   │     └─ ConnectionStringBuilderFactory.cs
   └─ Shared/
      ├─ Errors/                    # Shared error constants
      ├─ Exceptions/                # Shared exception types
      └─ Utils/SqlGuard.cs          # Safety gate for SELECT+LIMIT
```

## System At A Glance
- Entry point: SignalR `ChatHub.SendMessage(hashChatId, text)` decodes the chat id and calls `IChatMessageProcessor`.
- The processor saves the user message, creates a bot message with status `Answering`, builds a prompt from the project/database schema (`PromptBuilder`), and asks the LLM to return a JSON plan.
- Steps from the plan are executed sequentially via `IActionHandler` implementations; results are stored on `MessageStep` rows and in the in-memory `OrchestrationContext.Results`.
- Live updates go to the `chat_{chatId}` group with events `newMessage`, `updateMessage`, `updateStatus`, `stepStarted`, `stepCompleted`, and `tablePreview`.

## Agents And Actions
- Orchestrator (LLM plan writer)
  - Built in `PromptBuilder.BuildOrchestrationPrompt`. Inputs: user question, intro text, table schema, and rules (JSON-only response, SQL must be SELECT with LIMIT).
  - Model: `AiProviderFactory` returns GPT-4.1-mini (`AiModel.Gpt41Mini`) for orchestration and downstream handlers; OpenAI/DeepSeek/Gemini providers are available via configuration.
  - Output contract: `{ "version": "1.0", "steps": [ { "id": "s1", "type": "...", "args": { ... } } ] }` with unique step ids.
- ExecuteSql handler (`ExecuteSqlHandler`)
  - Args: `sql` (required), `rowLimit` (optional; defaults to `OrchestrationContext.DefaultRowLimit`, 200).
  - Guards: `SqlGuard.EnsureSelectWithLimit` enforces single-statement SELECT and injects a LIMIT; rejects DML/DDL.
  - Tooling: `ISqlExecutor` resolves the target database connection and returns query results as JSON; emits `tablePreview` for clients.
- Explain handler (`ExplainHandler`)
  - Args: `sourceStepId` pointing to a prior step. Produces a textual explanation of that step's output via GPT-4.1-mini.
- Summarize handler (`SummarizeHandler`)
  - Args: `use` array of step ids. Produces a consolidated natural-language answer; used as the final `Message.Answer` when present.
- Answer handler (`AnswerHandler`)
  - Args: optional `question`. Lightweight direct answer without SQL; used as a fallback.

## Data Contracts
- Context: `OrchestrationContext` carries `ProjectId`, `DatabaseId`, `UserId`, `DefaultRowLimit` (200), and a `Results` map keyed by step id.
- Step result: `StepResult { stepId, type, text?, data? }` is persisted as JSON on `MessageStep.OutputJson`. Step statuses: Pending | Running | Success | Failed.
- Message: `Message.Status` values are Pending | Answering | Success | Failed. Bot messages carry `AiAnswer` (raw plan) and optional `TableData`.
- Example orchestration response expected from the LLM:

- The prompt instructs the LLM to return JSON only (no markdown fences) and to avoid non-SELECT SQL.

## Configuration And Secrets
- API keys: `OpenAI:ApiKey`, `Gemini:ApiKey`, `DeepSeek:ApiKey`.
- Identity: `System:BotUserId` (must exist in the database; seeded by `BotUserSeeder` at startup).
- Models: `System:Ai:Model` in config, plus hardcoded `AiModel.Gpt41Mini` usage in `ChatMessageProcessor` and action handlers.
- Database: `ConnectionStrings:Default` for the app database; target database credentials are stored encrypted (base64) in the `Databases` table and decrypted per query.

## Extending The Agent
- Add a new step type: implement `IActionHandler`, register it in `ServiceCollectionExtensions`, and document the new `type` and args inside `PromptBuilder.BuildOrchestrationPrompt` so the orchestrator can emit it.
- If the new step returns user-visible data, push a SignalR event (similar to `tablePreview`) and include it in `MessageStep.OutputJson`.
- Adjust safety limits in `Shared/Utils/SqlGuard.cs` or `OrchestrationContext.DefaultRowLimit` if the query policy changes.
- Switch models/providers by editing `src/Api/Extensions/AiModelExtensions.cs` mappings or by changing the model requested in `ChatMessageProcessor`/handlers.

## Operational Notes
- REST `POST /api/chat/{chatId}/messages` only stores a placeholder message; full LLM orchestration runs through the SignalR hub.
- If a chat is not linked to a database (`Chat.DatabaseId` null), processing fails early.
- Step exceptions mark the bot message as `Failed` and persist the error string for clients; check `MessageStep.Error` for details.

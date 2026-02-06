# 1. Purpose of ChatMessageProcessor

`ChatMessageProcessor` is the runtime orchestrator used by chat SignalR flows to process one user message into a persisted bot response. It coordinates:

- user/bot message persistence in `Messages`
- orchestration plan generation via AI
- sequential step execution using registered `IActionHandler` handlers
- persistence of step state (`MessageStep`) and rendered output parts (`MessagePart`)
- optional table result materialization (`TableResult`) for SQL outputs
- real-time SignalR emissions (`newMessage`, `updateStatus`, `stepStarted`, `stepCompleted`, `messagePartAdded`, `updateMessage`)
- final message status and answer population

The class implements `IChatMessageProcessor` and exposes `HandleUserMessageAsync(long chatId, Guid senderId, string question)` as the external entry point.

# 2. High-level flow (from input to output)

1. Save user message (`Status=Success`) and persist it.
2. Start root tracing activity for the session.
3. Emit `newMessage` for the user message.
4. Create and persist bot message container (`Status=Answering`), emit `newMessage`.
5. Resolve AI provider, read chat context (`ProjectId`, `DatabaseId`), add trace tags.
6. Build orchestration prompt from intro, schema description, fixed rules string, and chat summary.
7. Call AI once for orchestration JSON plan (`GenerateAnswerAsync`).
8. Parse JSON and extract `steps`.
9. Build orchestration runtime context and execute steps sequentially:
   - persist start (`MessageStep`, status `Running`)
   - execute either special-cased `Answer` path or handler-based path
   - persist finish (`Success`/`Failed` + output/error)
   - render and persist `MessagePart` payloads as applicable
   - emit step and part events
10. After all steps, mark bot message `Success` and set `Answer` from:
    - latest `Summarize` step text if present, otherwise
    - latest non-empty text step result, otherwise
    - fallback text `"Готово."`
11. On failure at orchestration/step level, mark bot message `Failed` and set `ErrorMessage`.
12. Persist bot message updates, emit `updateMessage`, return bot message.
13. Clear `Activity.Current` in `finally`.

# 3. Detailed execution stages

## 3.1 Entry and initial persistence

- `HandleUserMessageAsync` calls `SaveUserMessageAsync`.
- `SaveUserMessageAsync` creates `Message` with:
  - new `Id`
  - `ChatId`, `SenderId`, `Question=text`
  - `CreatedAt=UtcNow`
  - `Status=MessageStatus.Success`
- Message is saved immediately via `_db.SaveChangesAsync()`.

## 3.2 Tracing root setup and user event

- `HandleUserMessageAsync` starts a tracing activity via `_tracing.StartRootSessionActivity(...)` using:
  - `sessionId = chatId.ToString()`
  - `chatId`, `senderId`, and `userMessage.Id`
- Then emits `newMessage` for the user message via `SendToClientsAsync`.

## 3.3 Bot message container creation

- `GenerateBotReplyAsync` creates `botMessage` with:
  - new `Id`
  - same `ChatId`
  - `SenderId = System:BotUserId` parsed in constructor
  - `Question = null`
  - `Status = MessageStatus.Answering`
  - `CreatedAt=UtcNow`
- Persists bot message and emits `newMessage` for it.

## 3.4 Orchestration planning

- AI provider is resolved with hardcoded model `AiModel.Gpt41Mini`.
- `GetChatContextAsync` loads chat row and enforces:
  - chat must exist
  - `chat.DatabaseId` must be non-null
- `AddChatContextTagsAsync` enriches `Activity.Current` with `project.id`, `db.id`, and optional `db.type` (from `Databases` table).
- Prompt components:
  - intro: `_promptBuilder.BuildIntro()`
  - schema: `_promptBuilder.BuildSchemaDescription(projectId, databaseId, userMessage.SenderId)`
  - rules: fixed string `"Только SELECT; всегда LIMIT; JSON строго по схеме;"`
  - summary window: config `Chat:SummaryRecentWindow` default `12`
  - chat summary: `_chatSummaryService.EnsureUpToDateAsync(chatId, summaryWindow, CancellationToken.None)`
  - orchestration prompt: `_promptBuilder.BuildOrchestrationPrompt(...)`
- Calls `ai.GenerateAnswerAsync(prompt)` and stores raw output in `botMessage.AiAnswer`.
- Parses raw output as JSON and requires root `steps` array, otherwise throws.

## 3.5 Step materialization and execution loop

- JSON `steps` are projected into runtime `Step(id, type, args)` list.
- `OrchestrationContext` is initialized with `ProjectId`, `DatabaseId`, `UserId`; `DefaultRowLimit` is implicit default (`200`) and `Results` starts empty.
- For each step:
  1. Emit `updateStatus` with `status="running:{step.Type}"` and detail `"step {step.Id} started"`.
  2. Persist step start as `MessageStep` (`Status="Running"`, `ArgsJson=step.Args.GetRawText()`, timestamps) and emit `stepStarted`.
  3. Execute logic:
     - **Special case `Answer`**: no handler call; extract text from `args.text` or `args.question`, produce `StepResult(Type="Answer", Text=...)`.
     - **Other step types**: resolve handler by case-insensitive `IActionHandler.Type`; missing handler throws.
  4. Store result in `ctx.Results[step.Id]`.
  5. Persist step finish (`Status="Success"`, `OutputJson=serialized StepResult`).
  6. Render result to message part(s) via `EmitResultAsMessagePartAsync`.
  7. Emit `stepCompleted` with success payload.
- Per-step exception path:
  - persist step finish with `Status="Failed"` and `Error=ex.Message`
  - create `Error` message part with payload `{ stepId, message }`
  - rethrow to outer catch

## 3.6 Finalization

- If loop completes:
  - set `botMessage.Status = Success`
  - compute `botMessage.Answer` from `ctx.Results`:
    1) last `Summarize` text
    2) else last non-empty text
    3) else `"Готово."`
- Outer catch in `GenerateBotReplyAsync` sets:
  - `botMessage.Status = Failed`
  - `botMessage.ErrorMessage = ex.Message`
- Method persists DB changes, emits `updateMessage`, and returns bot message.
- Caller (`HandleUserMessageAsync`) also calls `UpdateMessage(botMessage)` after `GenerateBotReplyAsync` returns.

# 4. Context handling

## 4.1 Chat context

- Context source is `Chats` table via `GetChatContextAsync(chatId)`.
- Required values:
  - `ProjectId`
  - `DatabaseId` (mandatory; null causes exception)

## 4.2 In-memory orchestration context

`OrchestrationContext` carries:

- `ProjectId`
- `DatabaseId`
- `UserId`
- `DefaultRowLimit = 200`
- mutable `Results: Dictionary<string, StepResult>`

`Results` is appended as each step succeeds and is used by dependent handlers (`BuildChart`, `Explain`, `Summarize`) and final answer selection logic.

## 4.3 Persisted conversational context

- `ChatSummaryService.EnsureUpToDateAsync(...)` is called before orchestration prompt generation.
- It may update `ChatSummaries` based on recent user questions and successful bot answers, then returns summary text used in prompt.

## 4.4 Trace context

- Root activity is created at the beginning of message handling.
- Additional tags (`project.id`, `db.id`, `db.type`) are attached when available.
- `Activity.Current` is always cleared in `finally` to avoid context carry-over between hub invocations.

# 5. AI interaction

## 5.1 Planning AI call in ChatMessageProcessor

- Provider: `_aiFactory.GetProvider(AiModel.Gpt41Mini)`.
- API used: `GenerateAnswerAsync(string prompt, CancellationToken cancellationToken = default)`.
- Input: composed orchestration prompt built from intro, rules, schema, chat summary, and user question.
- Output expectations:
  - parseable JSON text
  - root object containing `steps` array
- Constraints enforcement in processor:
  - hard fail when `steps` is absent or not an array
  - no schema validation beyond required properties used during projection (`id`, `type`, `args` expected)

## 5.2 AI inside handlers referenced by processor

When step type is handled via `IActionHandler`, some handlers invoke AI independently:

- `ExplainHandler`: calls AI with compacted source step data to generate explanation text.
- `SummarizeHandler`: calls AI to synthesize final response from selected prior step results.
- `AnswerHandler` exists and calls AI, but current `ChatMessageProcessor` special-cases `Answer` and does not route this step type to handler execution.

# 6. Data / SQL interaction

## 6.1 SQL execution path

- `ChatMessageProcessor` does not execute SQL directly.
- SQL is executed through `ExecuteSqlHandler` when a step has `type="ExecuteSql"`.
- `ExecuteSqlHandler`:
  - reads `args.sql` (required)
  - reads `args.rowLimit` or falls back to `ctx.DefaultRowLimit`
  - applies `SqlGuard.EnsureSelectWithLimit(sql, rowLimit)`
  - executes with `ISqlExecutor.ExecuteAsync(ctx.DatabaseId, safeSql)`
  - returns `StepResult.Data` as string payload expected to contain `{ columns, rows, rowCount, truncated }`

## 6.2 Table result persistence and part rendering

For `StepResult.Type == "ExecuteSql"` in `EmitResultAsMessagePartAsync`:

- If `result.Data` is JSON string:
  1. parse and require `columns` and `rows`
  2. derive `rowCount` from payload or rows length
  3. derive `truncated` from boolean property
  4. build preview (first `TablePreviewLimit`, constant `30`)
  5. persist `TableResult` with full columns/rows JSON and metadata (`ProjectId`, `DatabaseId`, `ChatId`, `MessageId`, `StepId`, `ExpiresAt=+7 days`)
  6. emit `Table` message part with `tableRef.resultId` and preview
- If `result.Data` is not string:
  - emit fallback `Table` payload with null `resultId`, empty preview/columns, and `raw` data

## 6.3 Chart and text part rendering

- For `BuildChart`:
  - requires `result.Data` non-null and non-string object
  - emits `Chart` part `{ stepId, title, spec }`
  - optionally emits `Text` part if `result.Text` exists
- For any step with non-empty `result.Text`:
  - emits `Text` part `{ stepId, text }`
- Empty result (no recognized data/text) emits nothing.

# 7. Observability / tracing (if present)

Tracing is integrated through `LangfuseTracing` and `System.Diagnostics.Activity`:

- Root activity name: `ai.session` via `StartRootSessionActivity`
- Root tags include:
  - `session.id`, `chat.id` (hashid), `user.id`, `session.type`
  - optional `message.id`
  - trace naming tags (`trace.name`, `langfuse.trace.name`, `langfuse.session.name`)
- Processor adds domain tags after resolving chat context:
  - `project.id`, `db.id`, optional `db.type`
- The processor itself does not open per-step child activities.
- Context leak prevention is explicit:
  - root starter clears inherited `Activity.Current`
  - processor `finally` calls `LangfuseTracing.ClearActivityContext()`

# 8. Error handling paths

## 8.1 Top-level message handling

- `HandleUserMessageAsync` does not catch exceptions from `GenerateBotReplyAsync`; it relies on `GenerateBotReplyAsync` internal catch for bot-level failures.
- `finally` always clears activity context.

## 8.2 Bot reply generation

`GenerateBotReplyAsync` wraps orchestration/planning/execution in `try/catch`:

- Any exception during AI call, JSON parsing, context retrieval, handler resolution, step execution propagation, or message part rendering leads to:
  - `botMessage.Status = Failed`
  - `botMessage.ErrorMessage = ex.Message`
- After catch, it still saves DB changes and emits `updateMessage`.

## 8.3 Step-level errors

Within each non-special or special step path:

- For handler path, inner `try/catch` handles per-step exceptions:
  - persist failed `MessageStep`
  - emit `Error` message part
  - rethrow to fail whole bot message processing
- For special-cased `Answer` path, there is no inner catch around extraction/rendering; failures propagate to outer catch.

## 8.4 Context validation errors

- Missing chat: throws `"Чат не найден"`.
- Missing chat database: throws `"У чата не указана база данных"`.

## 8.5 Implicit runtime assumptions that affect failures

- AI orchestration output must be valid JSON and include `steps` array.
- Each step item must contain accessible `id`, `type`, `args`; missing properties will throw during `GetProperty` calls.
- `System:BotUserId` must be present and parseable as `Guid` in configuration.
- `Context.UserIdentifier` (upstream in `ChatHub`) must be parseable `Guid`.

# 9. Summary of current behavior (facts only)

- `ChatMessageProcessor` is a synchronous-in-sequence orchestrator for one chat message, backed by EF Core persistence and SignalR fan-out.
- It stores both user and bot messages, then plans and executes AI-defined steps.
- It persists step lifecycle and user-visible parts incrementally as steps run.
- SQL behavior is delegated to `ExecuteSqlHandler` and `ISqlExecutor`, while processor converts SQL outputs into persisted table references and previews.
- The `Answer` step is handled inline in processor by extracting text from step args; handler-based `AnswerHandler` is not used for this step in this flow.
- Final bot answer is derived from step results (prefer `Summarize`, otherwise last text result, otherwise fixed fallback).
- Any failure marks bot message failed, stores error text, and still emits final `updateMessage`.
- Observability is activity-based with explicit anti-leak cleanup for SignalR invocation boundaries.
- Not evident from current code: transactional boundary guarantees across multi-save operations inside one message lifecycle.

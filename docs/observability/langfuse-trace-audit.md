# Langfuse Trace Audit — MindIxDb

## 1. Observed Behavior (What is happening now)
- `ai.session` activities are started inside `ChatMessageProcessor.HandleUserMessageAsync`, and the only tags applied there are `session.id`, `chat.id`, `user.id`, and `session.type`, so trace-level naming is not set explicitly beyond the activity name `ai.session`.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L68】【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L23-L27】
- All LLM calls (`llm.call`) are started via `LangfuseTracing.StartLlmCallActivity`, which increments a per-session step counter and does not establish a new trace root; it relies on the ambient `Activity.Current` context (if any).【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L29-L35】
- Chat context tags (`project.id`, `db.type`) are applied to `Activity.Current`, confirming that tracing depends on a current activity already being in scope, which can lead to all sessions being children of a long-lived parent trace if one exists (e.g., a SignalR connection activity).【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L214-L232】

## 2. Execution Entry Points

### SignalR (ChatHub)
- **File**: `MindIxDb/src/Api/Hubs/ChatHub.cs`.
- **Method**: `public async Task SendMessage(string hashChatId, string text)`.
- **Identifiers available**:
  - `hashChatId` (string) from client, decoded into `chatId` (long).
  - `userId` from `Context.UserIdentifier`.
  - These are available before calling `HandleUserMessageAsync` (the LLM entry path).【F:MindIxDb/src/Api/Hubs/ChatHub.cs†L35-L40】

### REST Controllers
- **No REST endpoint triggers an LLM call**. The `ChatsController` endpoints handle chat creation, retrieval, message listing, and placeholder message creation only; they do not invoke the AI provider or `ChatMessageProcessor`.【F:MindIxDb/src/Api/Controllers/ChatsController.cs†L28-L83】
- `MessageService.CreateMessageAsync` persists a placeholder message without any AI call, confirming REST does not initiate LLM work.【F:MindIxDb/src/Application/Services/MessageService.cs†L85-L122】

### Background / Hosted Services
- `LangfuseDiagnosticsHostedService` emits a diagnostic activity `langfuse.test` on startup but does not perform LLM calls or session orchestration.【F:MindIxDb/src/Infrastructure/Observability/LangfuseDiagnosticsHostedService.cs†L5-L27】

## 3. OpenTelemetry Setup
- `AddOpenTelemetry()` is configured in `Program.cs` with a service resource name `MindIxDb.Backend`, an `AlwaysOnSampler`, and the `MindIxDb.AI` activity source registered via `AddSource`.【F:MindIxDb/Program.cs†L40-L48】
- The OTLP exporter is conditionally enabled when `Langfuse.Enabled`, `Langfuse.Host`, and credentials are present; it targets `${Host}/api/public/otel/v1/traces` with HTTP/protobuf and Basic Auth headers.【F:MindIxDb/Program.cs†L50-L59】
- Langfuse configuration is bound from the `Langfuse` section in appsettings (Enabled/Host/PublicKey/SecretKey/LogPayloads).【F:MindIxDb/Program.cs†L22-L35】【F:MindIxDb/appsettings.json†L38-L44】
- `LangfuseOptions.HasCredentials()` is the gate for credential presence when enabling the exporter.【F:MindIxDb/src/Infrastructure/Observability/LangfuseOptions.cs†L3-L15】

## 4. Where Traces or Spans Are Started
- **ActivitySource creation**: `LangfuseTracing` defines `ActivitySourceName = "MindIxDb.AI"` and constructs a static `ActivitySource` instance used for all spans.【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L8-L12】
- **`ai.session`**: `StartSessionActivity()` calls `Source.StartActivity("ai.session", ActivityKind.Internal)` and resets the step counter; this activity is disposed by `using var activity` in `HandleUserMessageAsync`.【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L23-L27】【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L68】
- **`llm.call`**: `StartLlmCallActivity()` calls `Source.StartActivity("llm.call", ActivityKind.Internal)` and sets `llm.step`; each AI provider wraps the LLM call in `using var activity = _tracing.StartLlmCallActivity()` (disposed at scope end).【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L29-L35】【F:MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs†L22-L63】
- **Diagnostic span**: `StartDiagnosticActivity("langfuse.test")` is invoked at startup by `LangfuseDiagnosticsHostedService`.【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L37-L39】【F:MindIxDb/src/Infrastructure/Observability/LangfuseDiagnosticsHostedService.cs†L18-L24】
- **`Activity.Current` usage**: `ChatMessageProcessor.AddChatContextTagsAsync` applies tags to `Activity.Current`, indicating reliance on the ambient activity context rather than creating a new root activity there.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L214-L232】

## 5. ai.session Creation
- `ai.session` is created by `LangfuseTracing.StartSessionActivity()` and invoked once per `HandleUserMessageAsync` call; tags for `session.id`, `chat.id`, `user.id`, and `session.type` are set immediately after creation.【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L23-L27】【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L58】
- The activity is scoped to `HandleUserMessageAsync` via `using var activity`, meaning the session span lives for the duration of message handling (including orchestration and AI calls).【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L68】

## 6. llm.call Creation
- `llm.call` is created by `LangfuseTracing.StartLlmCallActivity()`, which increments `llm.step` to track the call order within a session.【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L29-L35】
- Each provider (`OpenAiProvider`, `GeminiProvider`, `DeepSeekProvider`) wraps `GenerateAnswerAsync` in `StartLlmCallActivity()` and sets LLM tags for model/system, input/output, latency, and token usage when available.【F:MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs†L22-L107】【F:MindIxDb/src/Infrastructure/AI/GeminiProvider.cs†L23-L120】【F:MindIxDb/src/Infrastructure/AI/DeepSeekProvider.cs†L24-L111】
- LLM calls happen in:
  - `ChatMessageProcessor.GenerateBotReplyAsync` for the orchestration plan prompt.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L87-L124】
  - `ChatSummaryService.EnsureUpToDateAsync` for summary updates.【F:MindIxDb/src/Application/Services/ChatSummaryService.cs†L45-L111】
  - `ExplainHandler`, `SummarizeHandler`, and `AnswerHandler` for step execution outputs.【F:MindIxDb/src/Application/Actions/ExplainHandler.cs†L15-L27】【F:MindIxDb/src/Application/Actions/SummarizeHandler.cs†L15-L34】【F:MindIxDb/src/Application/Actions/AnswerHandler.cs†L14-L27】

## 7. Available Correlation Identifiers
- **chatId (hash + long)**: `SendMessage` receives `hashChatId` and decodes it into `chatId` before invoking LLM processing, so both forms are available at entry to the LLM pipeline (hash as input, long for processing).【F:MindIxDb/src/Api/Hubs/ChatHub.cs†L35-L40】
- **userId**: Derived from `Context.UserIdentifier` in `ChatHub.SendMessage` and passed to `HandleUserMessageAsync` before any DB writes.【F:MindIxDb/src/Api/Hubs/ChatHub.cs†L35-L40】
- **messageId (user message)**: Created as a new `Guid` in `SaveUserMessageAsync` before `_db.SaveChangesAsync`, so it exists in memory before persistence and remains after save.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L70-L84】
- **messageId (bot message)**: Created as a new `Guid` in `GenerateBotReplyAsync` before `_db.SaveChangesAsync`, so it exists before and after persistence and is available before LLM calls begin in that method.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L87-L124】
- **projectId / databaseId**: Loaded from the chat record in `GetChatContextAsync` (after DB read) and then applied as tags via `AddChatContextTagsAsync` during processing.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L105-L108】【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L214-L232】【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L584-L595】

## 8. Root Cause Analysis: Why Everything Is One Trace
- `HandleUserMessageAsync` starts `ai.session` with `StartActivity` but does not explicitly clear or override the parent, so the session becomes a child of whatever `Activity.Current` exists in the ambient context (if the SignalR connection activity is long-lived, all sessions share the same trace).【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L23-L27】【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L68】
- `AddChatContextTagsAsync` explicitly writes to `Activity.Current`, confirming the tracing model depends on an ambient activity rather than creating a new root at the entry point, reinforcing the shared-parent scenario.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L214-L232】
- No code sets a trace name tag (only `session.id`, `chat.id`, `user.id`, `session.type`, `project.id`, `db.type`), so Langfuse may show traces as "Unnamed" if it expects explicit trace naming metadata beyond span names.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L58】【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L214-L232】
- `llm.call` spans are always children of the current activity (the `ai.session` span), so all LLM calls inherit the same root trace when `ai.session` is not a root itself.【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L29-L35】【F:MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs†L22-L63】

## 9. Minimal Fix Strategy (NO CODE)
- Start a **new root trace** at the user-message entry point (SignalR `ChatHub.SendMessage` or immediately inside `ChatMessageProcessor.HandleUserMessageAsync`), ensuring it is not parented to a long-lived ambient activity (e.g., the SignalR connection activity).【F:MindIxDb/src/Api/Hubs/ChatHub.cs†L35-L40】【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L68】
- Define **sessionId = chatId** using the existing `session.id` tag, and define **trace = one user message** by attaching a trace name derived from messageId or user question at the start of handling (currently only `session.id`/`chat.id`/`user.id`/`session.type` are set).【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L58】
- Keep all `llm.call` spans as children of the `ai.session` span by continuing to use `StartLlmCallActivity` inside providers and handlers; this preserves the current hierarchical structure while isolating each message to its own trace.【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L29-L35】【F:MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs†L22-L63】
- End the trace when `HandleUserMessageAsync` completes (the `using var activity` scope already does this), so each message is a bounded trace lifecycle.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L68】

---

## A. Search Queries Used
- `rg -l "ActivitySource"` → `docs/langfuse-checklist-result.md`, `docs/langfuse-debug-report.md`, `docs/langfuse-debug-result.md`, `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`, `MindIxDb/Program.cs`.
- `rg -l "StartActivity"` → `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`.
- `rg -l "Activity.Current"` → `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`.
- `rg -l "Langfuse"` → `docs/langfuse.md`, `docs/langfuse-checklist-result.md`, `docs/langfuse-debug-report.md`, `docs/langfuse-debug-result.md`, `MindIxDb/appsettings.json`, `MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs`, `MindIxDb/src/Infrastructure/AI/GeminiProvider.cs`, `MindIxDb/src/Infrastructure/AI/DeepSeekProvider.cs`, `MindIxDb/src/Infrastructure/Observability/LangfuseOptions.cs`, `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`, `MindIxDb/src/Infrastructure/Observability/LangfuseDiagnosticsHostedService.cs`, `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`, `MindIxDb/Program.cs`.
- `rg -l "ai.session"` → `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`.
- `rg -l "llm.call"` → `docs/langfuse.md`, `docs/langfuse-checklist-result.md`, `docs/langfuse-debug-report.md`, `docs/langfuse-debug-result.md`, `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`.
- `rg -l "OpenTelemetry"` → `docs/langfuse-checklist-result.md`, `docs/langfuse-debug-result.md`, `MindIxDb/MindIxDb.csproj`, `MindIxDb/Program.cs`.
- `rg -l "AddOpenTelemetry"` → `docs/langfuse-checklist-result.md`, `MindIxDb/Program.cs`.
- `rg -l "Otlp"` → `docs/langfuse-debug-report.md`, `MindIxDb/Program.cs`.
- `rg -l "Baggage"` → (no matches).
- `rg -l "SetTag"` → `MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs`, `MindIxDb/src/Infrastructure/AI/GeminiProvider.cs`, `MindIxDb/src/Infrastructure/AI/DeepSeekProvider.cs`, `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`, `MindIxDb/src/Infrastructure/Observability/LangfuseDiagnosticsHostedService.cs`, `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`.
- `rg -l "AddTag"` → (no matches).

## B. Files Reviewed
- `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`
- `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`
- `MindIxDb/src/Api/Hubs/ChatHub.cs`
- `MindIxDb/src/Api/Controllers/ChatsController.cs`
- `MindIxDb/src/Application/Services/MessageService.cs`
- `MindIxDb/src/Infrastructure/Observability/LangfuseDiagnosticsHostedService.cs`
- `MindIxDb/src/Infrastructure/Observability/LangfuseOptions.cs`
- `MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs`
- `MindIxDb/src/Infrastructure/AI/GeminiProvider.cs`
- `MindIxDb/src/Infrastructure/AI/DeepSeekProvider.cs`
- `MindIxDb/src/Application/Services/ChatSummaryService.cs`
- `MindIxDb/src/Application/Actions/ExplainHandler.cs`
- `MindIxDb/src/Application/Actions/SummarizeHandler.cs`
- `MindIxDb/src/Application/Actions/AnswerHandler.cs`
- `MindIxDb/Program.cs`
- `MindIxDb/appsettings.json`

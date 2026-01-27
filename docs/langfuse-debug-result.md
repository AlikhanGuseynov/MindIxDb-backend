# Langfuse OTLP debug result

## Checklist (PASS/FAIL)
| ID | Check | Status | Evidence (file:line) | Notes |
| --- | --- | --- | --- | --- |
| 1 | Langfuse options are bound from host appsettings | PASS | `MindIxDb/Program.cs:22-35` | Host loads `appsettings*.json` from content root. |
| 2 | Development appsettings override Langfuse settings | PASS | `MindIxDb/appsettings.Development.json:23-29` | Enabled=true, LogPayloads=true, KeysPresent=true (placeholders). |
| 3 | OTLP exporter uses HttpProtobuf, /api/public/otel, Basic auth header | PASS | `MindIxDb/Program.cs:49-58` | Protocol, endpoint, and header configured as required. |
| 4 | Exporter only registers when Enabled and keys present | PASS | `MindIxDb/Program.cs:49-58` | Conditional registration on Enabled + HasCredentials. |
| 5 | ActivitySource name is consistent | PASS | `MindIxDb/Program.cs:40-47`; `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs:8-35` | `MindIxDb.AI` matches. |
| 6 | Root activity `chat.message` exists | PASS | `MindIxDb/src/Application/Services/ChatMessageProcessor.cs:49-61` | Root span created with required tags. |
| 7 | Child activity `llm.call` exists | PASS | `MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs:22-81` | Provider/model/latency/tokens tagged. |
| 8 | Dev-only smoke test emits `langfuse.test` | PASS | `MindIxDb/src/Infrastructure/Observability/LangfuseDiagnosticsHostedService.cs:18-24`; `MindIxDb/Program.cs:36-39` | Hosted service gated by Development. |
| 9 | Safe startup diagnostics log exporter status | PASS | `MindIxDb/Program.cs:106-124` | Logs Environment/Enabled/Host/KeysPresent/Exporter without secrets. |
| 10 | Exporter error visibility (DEV-only) enabled | PASS | `MindIxDb/Program.cs:17-21` | OpenTelemetry logging filters enabled in Development. |
| 11 | Build passes | FAIL | command: `dotnet build MindIxDb.sln` | `dotnet` not available in this environment. |

## Exact root cause (one sentence)
Traces are not exported because the OTLP exporter is not enabled at runtime when Langfuse credentials are missing or the app runs under Production settings with empty keys, so no spans reach Langfuse.

## What changed
- Added Development-only OpenTelemetry exporter diagnostics logging to surface OTLP HTTP errors in app logs. (`MindIxDb/Program.cs:17-21`)

## How to validate in Langfuse UI
1. Run the API with `ASPNETCORE_ENVIRONMENT=Development` and real Langfuse keys configured.
2. Confirm startup log shows `Exporter=enabled` and no OTLP errors.
3. On startup, verify a `langfuse.test` trace appears in Langfuse (Traces list).
4. Send a chat message and confirm a trace with root `chat.message` and child `llm.call` spans appears.

# Langfuse tracing debug report

## Summary
Static verification confirms the Langfuse OTLP exporter is configured with HTTP/protobuf, the `/api/public/otel` endpoint, and Basic Auth headers. Instrumentation uses the `MindIxDb.AI` ActivitySource for both `chat.message` and `llm.call`. The most likely reason traces are not appearing is that the exporter is not being registered at runtime because the Langfuse credentials are missing (or the environment is running as Production, which uses empty placeholders). This is now observable via startup diagnostics and a development-only test activity. 【F:MindIxDb/Program.cs†L16-L119】【F:MindIxDb/appsettings.Production.json†L1-L9】【F:MindIxDb/appsettings.Development.json†L1-L30】

## Verification table
| Check | Result | Evidence |
| --- | --- | --- |
| OTLP exporter uses HTTP/protobuf | PASS | `OtlpExportProtocol.HttpProtobuf` configured in `Program.cs`.【F:MindIxDb/Program.cs†L35-L53】 |
| OTLP endpoint ends with `/api/public/otel` | PASS | `Endpoint = new Uri($"{Host}/api/public/otel")` configured in `Program.cs`.【F:MindIxDb/Program.cs†L47-L52】 |
| Authorization header uses `Basic <base64>` | PASS | Header set as `Authorization=Basic ...` in `Program.cs`.【F:MindIxDb/Program.cs†L47-L52】 |
| Exporter registration is conditional on Enabled + keys | PASS | Exporter only added when `Enabled` and `HasCredentials` are true.【F:MindIxDb/Program.cs†L44-L53】【F:MindIxDb/src/Infrastructure/Observability/LangfuseOptions.cs†L1-L15】 |
| Langfuse config section exists in appsettings | PASS | `Langfuse` section in `appsettings.json`, `Development`, and `Production`.【F:MindIxDb/appsettings.json†L38-L44】【F:MindIxDb/appsettings.Development.json†L23-L29】【F:MindIxDb/appsettings.Production.json†L1-L8】 |
| ActivitySource name matches registration | PASS | `MindIxDb.AI` used in `AddSource` and `LangfuseTracing`.【F:MindIxDb/Program.cs†L35-L43】【F:MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs†L8-L35】 |
| Root activity `chat.message` is created | PASS | `HandleUserMessageAsync` starts `chat.message`.【F:MindIxDb/src/Application/Services/ChatMessageProcessor.cs†L49-L61】 |
| Child activity `llm.call` is created | PASS | Providers start `llm.call` via `LangfuseTracing`.【F:MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs†L22-L35】【F:MindIxDb/src/Infrastructure/AI/GeminiProvider.cs†L23-L36】【F:MindIxDb/src/Infrastructure/AI/DeepSeekProvider.cs†L24-L37】 |

## Root cause found
**Exporter likely disabled at runtime due to missing credentials or Production environment.**
- Exporter is only registered when `Langfuse.Enabled=true` **and** `PublicKey`/`SecretKey` are non-empty. If the environment defaults to Production, `appsettings.Production.json` contains empty keys, which disables the exporter. This would result in zero traces in Langfuse even though instrumentation is present. 【F:MindIxDb/Program.cs†L44-L53】【F:MindIxDb/appsettings.Production.json†L1-L9】
- The new startup diagnostics log now makes this explicit by printing whether the exporter is enabled and why it is disabled (without revealing secrets). 【F:MindIxDb/Program.cs†L101-L119】

## Minimal fix steps (required)
1. Ensure the app is running with `ASPNETCORE_ENVIRONMENT=Development` (or another environment with non-empty Langfuse keys).
2. Populate `Langfuse.PublicKey` and `Langfuse.SecretKey` in the active environment config file (Development recommended).
3. Confirm startup logs show `Exporter=enabled`.
4. Send a chat message and verify traces in Langfuse.

## Validation steps (after fix)
1. Start the API in Development.
2. Check logs for the startup line: `Langfuse startup: ... Exporter=enabled`.
3. Ensure a `langfuse.test` activity appears in Langfuse (development-only).
4. Send a chat message and verify a trace with `chat.message` and `llm.call` spans.

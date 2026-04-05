# Implementation Plan: Agent Query Workflow

**Branch**: `001-agent-query-workflow` | **Date**: 2026-04-05 | **Spec**: [spec.md](C:\Users\Alixan\Desktop\mi-git\MindIxDb-backend\specs\001-agent-query-workflow\spec.md)
**Input**: Feature specification from `/specs/001-agent-query-workflow/spec.md`

**Note**: This template is filled in by the `/speckit.plan` command. See `.specify/templates/plan-template.md` for the execution workflow.

## Summary

Refactor the current one-shot chat orchestration into a feature-flagged agent runtime that runs a bounded `Plan -> Execute -> Observe -> repeat -> Output` loop. The implementation will keep `ChatMessageProcessor` as the entrypoint, introduce `IAgentOrchestrator`, `IAgentPlanner`, and `IAgentObserver` in the Application layer, and reuse the existing AI providers, SQL execution stack, `MessageStep`, `MessagePart`, `TableResult`, and SignalR event contract so current clients continue to work.

## Technical Context

**Language/Version**: C# / .NET 8 (`net8.0`)  
**Primary Dependencies**: ASP.NET Core Web API, SignalR, EF Core 8, Npgsql, Dapper, OpenTelemetry, existing `IAiProviderFactory`-based LLM providers  
**Storage**: PostgreSQL for app state plus connected external project databases executed through `ISqlExecutor`  
**Testing**: xUnit, EF Core InMemory, existing integration-style tests in `MindIxDb.Tests`  
**Target Platform**: ASP.NET Core backend service hosting HTTP + SignalR endpoints  
**Project Type**: Backend web service  
**Performance Goals**: Preserve current streaming behavior and keep standard analytical responses within the spec target of 30 seconds while supporting bounded retries  
**Constraints**: Preserve current REST and SignalR contracts where possible; keep SQL read-only and guarded; keep logic in Application/Infrastructure boundaries; introduce `AgentRuntime:UseAgent` feature flag; avoid large schema changes unless strictly required  
**Scale/Scope**: One authorized user question per run, one active project/database context per run, bounded iterative planning/execution loop, reuse existing step/message artifacts for traceability

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

- [x] Boundaries are preserved: Domain stays unchanged or minimally extended; new orchestration, planning, observation, and tool coordination live in Application behind interfaces and reuse Infrastructure implementations through existing abstractions.
- [x] Tenant isolation is explicit: `ChatMessageProcessor` already resolves chat/project/database context; the new orchestrator will receive that scoped context and may only use approved project/database identifiers from the active chat.
- [x] SQL safety is defined: all generated SQL continues through `SqlGuard` and `ISqlExecutor`, remains read-only, single-statement, and limited before execution.
- [x] AI and agent behavior is constrained: high-level plan output and low-level tool requests will be schema-validated, restricted to allowed tools, bounded by iteration/failure limits, and persisted as observable steps.
- [x] Testing and diagnostics are planned: unit coverage will target planner/orchestrator/observer/tool mapping logic, and integration coverage will target feature-flag switching, step persistence, retry/refinement behavior, and SignalR-compatible outputs.

## Project Structure

### Documentation (this feature)

```text
specs/001-agent-query-workflow/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   └── chat-agent-runtime.md
└── tasks.md
```

### Source Code (repository root)

```text
MindIxDb/
├── Program.cs
├── appsettings.json
└── src/
    ├── Api/
    │   ├── Controllers/
    │   ├── Extensions/
    │   └── Hubs/
    ├── Application/
    │   ├── Actions/
    │   ├── DTOs/
    │   ├── Interfaces/
    │   ├── Orchestration/
    │   └── Services/
    ├── Domain/
    │   ├── Entities/
    │   └── Enums/
    ├── Infrastructure/
    │   ├── AI/
    │   ├── DbContexts/
    │   ├── Repositories/
    │   └── SqlEngines/
    └── Shared/
        ├── Exceptions/
        └── Utils/

MindIxDb.Tests/
├── IntegrationTests.cs
├── PromptBuilderTests.cs
├── ChatSummaryServiceTests.cs
└── Services/
```

**Structure Decision**: Keep the existing single backend project plus test project. Add the new agent abstractions under `MindIxDb/src/Application` and keep Api/Hub signatures stable. Reuse current Infrastructure AI and SQL components instead of introducing a parallel execution stack.

## Phase 0 Findings

- The existing `ChatMessageProcessor` already owns message lifecycle, SignalR emissions, and persistence of `MessageStep` / `MessagePart`, so it should become a runtime switch rather than be replaced.
- The current `Step`, `StepResult`, `OrchestrationContext`, and `IActionHandler` contracts are close to the target execution model and can be evolved into agent execution contracts without disturbing clients.
- The cleanest compatibility path is to persist the high-level plan and observations as structured JSON within existing step artifacts instead of adding new tables up front.
- The loop should distinguish planning, tool execution, and observation/refinement, but only the tool-execution layer should touch SQL or external AI calls.

## Phase 1 Design Focus

- Add `IAgentOrchestrator`, `IAgentPlanner`, `IAgentObserver`, `ISqlGenerationTool`, `ISqlExecutionTool`, and `IResultInterpreter` in Application.
- Introduce runtime models for `AgentExecutionContext`, `AgentExecutionPlan`, `AgentExecutionStep`, and `AgentRunState`.
- Feature-flag the orchestration path through `AgentRuntime:UseAgent` so legacy behavior remains available during rollout.
- Keep `MessageStep`, `MessagePart`, `TableResult`, and current SignalR events as the persisted/public trace surface, extending JSON payloads only where necessary.
- Add unit and integration coverage for retries, replanning, failure thresholds, final-answer stop conditions, and compatibility of emitted message artifacts.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| None | N/A | N/A |

# Tasks: Agent Query Workflow

**Input**: Design documents from `/specs/001-agent-query-workflow/`
**Prerequisites**: plan.md (required), spec.md (required for user stories), research.md, data-model.md, contracts/

**Tests**: Include test tasks whenever the feature changes business rules, access control, SQL
execution, orchestration, persistence, or other critical backend behavior. Unit coverage for
business rules and integration coverage for critical workflows are expected by the constitution.

**Organization**: Tasks are grouped by user story to enable independent implementation and testing of each story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: Which user story this task belongs to (e.g., US1, US2, US3)
- Include exact file paths in descriptions

## Path Conventions

- Backend project: `MindIxDb/`
- Test project: `MindIxDb.Tests/`
- Feature docs: `specs/001-agent-query-workflow/`

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Add configuration and scaffold the agent runtime entry points without changing behavior yet

- [X] T001 Add `AgentRuntime` feature-flag and loop settings in `MindIxDb/appsettings.json`
- [X] T002 [P] Create agent runtime option binding in `MindIxDb/src/Application/DTOs/Agent/AgentRuntimeOptions.cs`
- [X] T003 [P] Create agent runtime interface definitions in `MindIxDb/src/Application/Interfaces/IAgentOrchestrator.cs`, `MindIxDb/src/Application/Interfaces/IAgentPlanner.cs`, `MindIxDb/src/Application/Interfaces/IAgentObserver.cs`, `MindIxDb/src/Application/Interfaces/ISqlGenerationTool.cs`, `MindIxDb/src/Application/Interfaces/ISqlExecutionTool.cs`, and `MindIxDb/src/Application/Interfaces/IResultInterpreter.cs`
- [X] T004 [P] Create runtime model types in `MindIxDb/src/Application/Orchestration/AgentExecutionModels.cs`

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Build the shared agent runtime plumbing that all user stories depend on

**⚠️ CRITICAL**: No user story work can begin until this phase is complete

- [X] T005 Register agent runtime services and options in `MindIxDb/src/Api/Extensions/ServiceCollectionExtensions.cs`
- [X] T006 Implement planner prompt composition and plan parsing in `MindIxDb/src/Application/Services/AgentPlanner.cs` and update shared prompt helpers in `MindIxDb/src/Application/Services/PromptBuilder.cs`
- [X] T007 [P] Implement SQL generation and SQL execution tool wrappers in `MindIxDb/src/Application/Services/SqlGenerationTool.cs` and `MindIxDb/src/Application/Services/SqlExecutionTool.cs`
- [X] T008 [P] Implement result interpretation service in `MindIxDb/src/Application/Services/ResultInterpreter.cs`
- [X] T009 Implement observer decisions and bounded loop policy in `MindIxDb/src/Application/Services/AgentObserver.cs`
- [X] T010 Implement shared message-step and message-part trace helpers for agent runs in `MindIxDb/src/Application/Services/AgentTraceWriter.cs`
- [X] T011 Update `MindIxDb/src/Domain/Entities/MessageStep.cs` and `MindIxDb/src/Application/DTOs/Message/MessageStepDto.cs` to carry minimal agent metadata without breaking current clients
- [X] T012 Add foundational unit coverage for planner parsing, observer decisions, and tool validation in `MindIxDb.Tests/AgentPlannerTests.cs`, `MindIxDb.Tests/AgentObserverTests.cs`, and `MindIxDb.Tests/SqlToolTests.cs`

**Checkpoint**: Foundation ready - user story implementation can now begin in parallel

---

## Phase 3: User Story 1 - Answer a Project Question (Priority: P1) 🎯 MVP

**Goal**: Deliver a feature-flagged agent runtime that answers a project-scoped question through a high-level plan plus concrete execution loop

**Independent Test**: Ask a project-scoped question with known expected data and verify the final answer is grounded in current-run results while staying within the active project/database scope.

### Tests for User Story 1

- [X] T013 [P] [US1] Add orchestrator unit tests for single-run plan/execute/output behavior in `MindIxDb.Tests/AgentOrchestratorTests.cs`
- [X] T014 [P] [US1] Add integration coverage for agent-enabled happy-path chat processing in `MindIxDb.Tests/IntegrationTests.cs`

### Implementation for User Story 1

- [X] T015 [P] [US1] Implement the bounded agent loop and stop conditions in `MindIxDb/src/Application/Services/AgentOrchestrator.cs`
- [X] T016 [US1] Refactor `MindIxDb/src/Application/Services/ChatMessageProcessor.cs` to delegate to `IAgentOrchestrator` when `AgentRuntime:UseAgent` is enabled and keep the legacy path intact
- [X] T017 [US1] Persist high-level plan snapshots and execution attempts through `MindIxDb/src/Application/Services/AgentTraceWriter.cs` and `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`
- [X] T018 [US1] Map agent execution results back into existing `MessagePart` and `TableResult` artifacts in `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`
- [X] T019 [US1] Preserve tenant and project/database scoping across the agent context in `MindIxDb/src/Application/Services/AgentOrchestrator.cs` and `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`

**Checkpoint**: At this point, User Story 1 should be fully functional and testable independently

---

## Phase 4: User Story 2 - Recover from Weak or Failed Steps (Priority: P2)

**Goal**: Let the runtime observe empty, invalid, or failed results and retry or replan within configured limits instead of returning a blind answer

**Independent Test**: Trigger an empty, invalid, or rejected first attempt and verify the agent either retries/replans to recover or ends with an explicit bounded failure reason.

### Tests for User Story 2

- [X] T020 [P] [US2] Add unit tests for retry, replan, and failure-threshold decisions in `MindIxDb.Tests/AgentObserverTests.cs`
- [X] T021 [P] [US2] Add integration coverage for recoverable and terminal failure runs in `MindIxDb.Tests/IntegrationTests.cs`

### Implementation for User Story 2

- [X] T022 [P] [US2] Extend `MindIxDb/src/Application/Services/AgentPlanner.cs` to refine plans from prior observations and failed attempts
- [X] T023 [US2] Extend `MindIxDb/src/Application/Services/AgentOrchestrator.cs` to loop through retry/replan states using `AgentRunState`
- [X] T024 [US2] Capture validation failures, execution failures, empty results, and terminal inability-to-answer outcomes in `MindIxDb/src/Application/Services/AgentTraceWriter.cs` and `MindIxDb/src/Application/Services/ChatMessageProcessor.cs`
- [X] T025 [US2] Ensure SQL safety and allowed-action enforcement remain active during retries in `MindIxDb/src/Application/Services/SqlGenerationTool.cs`, `MindIxDb/src/Application/Services/SqlExecutionTool.cs`, and `MindIxDb/src/Shared/Utils/SqlGuard.cs`

**Checkpoint**: At this point, User Stories 1 AND 2 should both work independently

---

## Phase 5: User Story 3 - Inspect How the Answer Was Produced (Priority: P3)

**Goal**: Make the high-level plan, action attempts, observations, retries, and stop reasons inspectable through existing persisted artifacts and socket events

**Independent Test**: Complete and fail separate runs and verify the stored steps and emitted message updates reveal the plan, observations, retries, and final outcome in order.

### Tests for User Story 3

- [X] T026 [P] [US3] Add unit tests for trace serialization and message-step metadata mapping in `MindIxDb.Tests/AgentTraceWriterTests.cs`
- [X] T027 [P] [US3] Add integration coverage for inspectable trace output and SignalR-compatible step events in `MindIxDb.Tests/IntegrationTests.cs`

### Implementation for User Story 3

- [X] T028 [P] [US3] Persist plan revisions, observation payloads, and stop reasons in `MindIxDb/src/Application/Services/AgentTraceWriter.cs` and `MindIxDb/src/Domain/Entities/MessageStep.cs`
- [X] T029 [US3] Extend `MindIxDb/src/Application/Services/ChatMessageProcessor.cs` and `MindIxDb/src/Application/DTOs/Message/MessagePartResDto.cs` to emit minimal non-breaking trace metadata in existing payloads
- [X] T030 [US3] Add structured logging and tracing tags for agent plan, iteration, and outcome details in `MindIxDb/src/Application/Services/AgentOrchestrator.cs` and `MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs`

**Checkpoint**: All user stories should now be independently functional

---

## Phase 6: Polish & Cross-Cutting Concerns

**Purpose**: Finalize documentation, rollout safety, and regression coverage across all stories

- [ ] T031 [P] Document the agent runtime rollout and fallback workflow in `specs/001-agent-query-workflow/quickstart.md` and `AGENTS.md`
- [ ] T032 Validate feature-flag-off backward compatibility and clean up obsolete one-shot orchestration code in `MindIxDb/src/Application/Services/ChatMessageProcessor.cs` and related agent-runtime classes
- [ ] T033 [P] Run and stabilize the full regression suite for legacy and agent-enabled modes in `MindIxDb.Tests/IntegrationTests.cs` and `MindIxDb.Tests/AgentOrchestratorTests.cs`

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No dependencies; can start immediately
- **Foundational (Phase 2)**: Depends on Setup completion; blocks all user stories
- **User Story 1 (Phase 3)**: Depends on Foundational completion
- **User Story 2 (Phase 4)**: Depends on User Story 1 core orchestrator flow being in place
- **User Story 3 (Phase 5)**: Depends on persisted agent execution and observation data from User Stories 1 and 2
- **Polish (Phase 6)**: Depends on completion of the desired user stories

### User Story Dependencies

- **User Story 1 (P1)**: First deliverable and MVP; no dependency on other user stories once the foundation is complete
- **User Story 2 (P2)**: Builds on US1 by adding retry/replan behavior and richer terminal failure handling
- **User Story 3 (P3)**: Builds on US1 and US2 by exposing the full inspectable trace

### Within Each User Story

- Tests should be written before or alongside implementation so they can fail before sign-off
- Runtime models and interfaces come before orchestrator wiring
- Orchestrator and tools come before `ChatMessageProcessor` delegation
- Trace persistence must be in place before story completion
- Observability and validation must be in place before story sign-off

### Parallel Opportunities

- T002, T003, and T004 can run in parallel during Setup
- T007 and T008 can run in parallel after planner contracts exist
- T013 and T014 can run in parallel for US1
- T020 and T021 can run in parallel for US2
- T026 and T027 can run in parallel for US3
- T031 and T033 can run in parallel during Polish

---

## Parallel Example: User Story 1

```bash
# Launch User Story 1 test work together:
Task: "T013 [US1] Add orchestrator unit tests in MindIxDb.Tests/AgentOrchestratorTests.cs"
Task: "T014 [US1] Add integration coverage in MindIxDb.Tests/IntegrationTests.cs"

# Launch User Story 1 implementation work with disjoint files:
Task: "T015 [US1] Implement agent loop in MindIxDb/src/Application/Services/AgentOrchestrator.cs"
Task: "T017 [US1] Persist plan snapshots in MindIxDb/src/Application/Services/AgentTraceWriter.cs and MindIxDb/src/Application/Services/ChatMessageProcessor.cs"
```

---

## Parallel Example: User Story 2

```bash
# Launch User Story 2 tests together:
Task: "T020 [US2] Add retry/replan unit tests in MindIxDb.Tests/AgentObserverTests.cs"
Task: "T021 [US2] Add failure-path integration tests in MindIxDb.Tests/IntegrationTests.cs"

# Launch separate implementation files in parallel:
Task: "T022 [US2] Extend replanning logic in MindIxDb/src/Application/Services/AgentPlanner.cs"
Task: "T025 [US2] Harden retry-time validation in MindIxDb/src/Application/Services/SqlGenerationTool.cs and MindIxDb/src/Application/Services/SqlExecutionTool.cs"
```

---

## Parallel Example: User Story 3

```bash
# Launch User Story 3 tests together:
Task: "T026 [US3] Add trace serialization unit tests in MindIxDb.Tests/AgentTraceWriterTests.cs"
Task: "T027 [US3] Add trace visibility integration tests in MindIxDb.Tests/IntegrationTests.cs"

# Launch trace persistence and observability work separately:
Task: "T028 [US3] Persist trace metadata in MindIxDb/src/Application/Services/AgentTraceWriter.cs"
Task: "T030 [US3] Add agent tracing in MindIxDb/src/Application/Services/AgentOrchestrator.cs and MindIxDb/src/Infrastructure/Observability/LangfuseTracing.cs"
```

---

## Implementation Strategy

### MVP First (User Story 1 Only)

1. Complete Phase 1: Setup
2. Complete Phase 2: Foundational
3. Complete Phase 3: User Story 1
4. Validate the happy-path question flow with `AgentRuntime:UseAgent=true`
5. Keep `AgentRuntime:UseAgent=false` as the fallback release path

### Incremental Delivery

1. Ship the foundational runtime and US1 behind the feature flag
2. Add US2 bounded recovery and replan behavior
3. Add US3 inspectable trace improvements
4. Finish with polish and regression hardening

### Parallel Team Strategy

1. One developer handles configuration and DI scaffolding
2. One developer handles planner/observer/tool services
3. One developer handles orchestration and trace persistence
4. Integration test and polish work starts after the feature phases stabilize

---

## Notes

- All tasks follow the required checklist format with task ID, optional `[P]`, story label where required, and explicit file paths
- Tests are included because this feature changes orchestration, SQL execution flow, persistence, and observability
- User Story 1 is the suggested MVP scope
- No extension hooks were found because `.specify/extensions.yml` is not present in this repository

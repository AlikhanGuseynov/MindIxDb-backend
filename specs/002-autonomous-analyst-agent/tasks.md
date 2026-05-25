# Tasks: Autonomous Analyst Agent

**Input**: `overview.md`, `architecture.md`, `evals-and-metrics.md`, `release-plan.md`

**Current baseline**: `specs/001-agent-query-workflow/` and the existing agent runtime under `MindIxDb/src/Application/Services/Agent*.cs`

**Goal**: Implement a top-tier autonomous analytical behavior layer on top of the current agent runtime.

## Format

`[ID] [P?] [Area] Description`

- `[P]` means the task can be done in parallel with other tasks if file ownership does not conflict.
- Each task includes target paths and acceptance criteria.
- Tests are mandatory for runtime behavior, planner contracts, observer decisions, memory, and eval scoring.

## Phase 0: Baseline and Scope Lock

**Purpose**: Prevent vague implementation. Establish exactly what "top-tier analyst" means in this product before changing behavior.

- [X] T001 [Analysis] Capture 20 current agent runs across simple SQL, comparison, anomaly, and RCA questions. Store anonymized findings in `MindIxDb-backend/specs/002-autonomous-analyst-agent/baseline-runs.md`.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/AgentTraceWriter.cs`
  - Acceptance: Each run records user question, plan, SQL/tools used, final answer, failure mode, and missing analytical behavior.
  - Done: Created `baseline-runs.md` with 20 code-inspection baseline profiles covering simple SQL, trends, comparison, cohort, funnel, RCA, anomaly, contradiction, no-answer, ambiguity, chart/table requests, empty results, SQL failure, and multi-step investigation. Marked the baseline as representative rather than live-run evidence because no controlled run history or eval dataset was provided.

- [X] T002 [Analysis] Define 30-50 target user scenarios in `MindIxDb-backend/specs/002-autonomous-analyst-agent/scenarios.md`.
  - Include: metric lookup, trend, comparison, RCA, anomaly, cohort, funnel, segmentation, no-answer cases, contradiction cases.
  - Acceptance: Each scenario has expected behavior, not only expected text.
  - Done: Created `scenarios.md` with 40 target behavior scenarios covering metric lookup, trend, comparison, root-cause analysis, anomaly investigation, cohort, funnel, segmentation, contradiction, no-answer, recommendation, memory, context follow-up, and validation cases. Each scenario defines expected investigation behavior, required evidence, final answer behavior, and forbidden behavior.

- [X] T003 [Analysis] Create a quality rubric in `MindIxDb-backend/specs/002-autonomous-analyst-agent/quality-rubric.md`.
  - Acceptance: Rubric scores correctness, groundedness, hypothesis quality, evidence quality, uncertainty handling, and next-best-analysis quality.
  - Done: Created `quality-rubric.md` with a 1-5 scoring scale across intent framing, decomposition, metric quality, data reconnaissance, hypothesis generation/testing, comparative analysis, RCA, anomaly investigation, contradiction handling, evidence grounding, uncertainty handling, next-best analysis, business usefulness, and autonomy. Added weighted scoring, release interpretation, and critical failure rules.

- [X] T004 [Analysis] Decide release modes and query budgets in `MindIxDb/appsettings.json`.
  - Target options: quick, standard, deep.
  - Acceptance: Product owner agrees when the agent should stop, ask clarification, or continue investigating.
  - Done: Added `AgentRuntime:Mode` and `AgentRuntime:Modes` for `quick`, `standard`, and `deep` budgets in `MindIxDb/appsettings.json`, including max iterations, SQL query budgets, recoverable failure limits, confidence thresholds, data profiling requirements, validation requirements, and clarification policy. Added matching typed options in `AgentRuntimeOptions`; runtime selection logic is intentionally deferred to `T043`.

## Phase 1: Analytical Runtime Contracts

**Purpose**: Make analytical thinking first-class in code instead of prompt-only behavior.

- [X] T010 [Contracts] Replace string-only analytical fields with structured models in `MindIxDb/src/Application/Orchestration/AgentAnalyticalModels.cs`.
  - Add: `InvestigationGoal`, `BusinessQuestion`, `MetricDefinition`, `DataProfile`, `Hypothesis`, `Evidence`, `Finding`, `Contradiction`, `Assumption`, `Uncertainty`, `NextBestAnalysis`, `DecisionRecommendation`.
  - Acceptance: Models serialize cleanly to JSON and can be persisted in current trace artifacts.
  - Done: Added `AgentAnalyticalModels.cs` with structured investigation goal, business question, metric definition, data profile, hypothesis, evidence, finding, contradiction, assumption, uncertainty, next-best-analysis, decision recommendation, and confidence assessment models. Kept the models serialization-friendly and disconnected from runtime flow so `T011` can wire them separately.

- [X] T011 [Contracts] Update `MindIxDb/src/Application/Orchestration/AgentExecutionModels.cs` to reference structured analytical models.
  - Acceptance: `AgentInvestigationState` no longer relies only on `List<string>` for hypotheses, evidence, findings, contradictions, and assumptions.
  - Done: Updated `AgentInvestigationState` to store structured `InvestigationGoal`, `BusinessQuestion`, `MetricDefinition`, `Hypothesis`, `Evidence`, `Finding`, `Assumption`, `Contradiction`, `Uncertainty`, `NextBestAnalysis`, and `DecisionRecommendation` objects. Added state mutation helpers and updated `AgentOrchestrator` to populate structured investigation state from plans and observations.

- [X] T012 [Contracts] Add status transitions for hypotheses.
  - Target statuses: `Proposed`, `Testing`, `Supported`, `Weakened`, `Rejected`, `Unresolved`.
  - Acceptance: Invalid transitions are rejected by unit tests.
  - Done: Added `HypothesisStatusPolicy` with canonical statuses and allowed transitions, added `Hypothesis.TryTransitionTo`, and updated `AgentInvestigationState.AddHypothesis` to normalize new statuses and reject invalid existing-hypothesis transitions. Automated unit-test coverage is deferred by user instruction to avoid writing test code.

- [X] T013 [P] [Contracts] Add confidence and uncertainty reason codes.
  - Paths: `MindIxDb/src/Application/Orchestration/AgentAnalyticalModels.cs`, `MindIxDb.Tests/AgentAnalyticalModelTests.cs`
  - Acceptance: Confidence must include a level and reason; high confidence is impossible without evidence.
  - Done: Added canonical `ConfidenceLevels`, `ConfidenceReasonCodes`, and `UncertaintyReasonCodes`; extended `ConfidenceAssessment` with evidence ids and evidence-backed high-confidence detection; changed high-confidence creation to require evidence ids; added uncertainty reason codes to remaining-unknown capture. Test-file work is deferred by user instruction to avoid writing test code.

- [X] T014 [P] [Contracts] Define analytical step metadata contract.
  - Paths: `MindIxDb/src/Application/DTOs/Message/ChatMessageStepDto.cs`, `MindIxDb/src/Application/DTOs/Message/MessagePartMetadata.cs`
  - Acceptance: Steps can expose purpose, hypothesis id, evidence ids, and presentation mode without breaking existing clients.
  - Done: Extended chat step DTO metadata with optional analytical purpose, hypothesis id, evidence ids, and presentation mode; updated metadata serialization/extraction helpers; extended agent trace writing to persist analytical step metadata from `AgentExecutionStep.Metadata` while preserving backward compatibility for existing clients.

## Phase 2: Planner Upgrade

**Purpose**: Turn planning into investigation design.

- [X] T020 [Planner] Rewrite `PromptBuilder.BuildAgentPlanPrompt` to require investigation strategy fields.
  - Path: `MindIxDb/src/Application/Services/PromptBuilder.cs`
  - Acceptance: Planner output includes investigation goal, normalized business question, assumptions, metric definition or metric-definition step, hypotheses or hypothesis-generation step, validation strategy, and stop criteria.
  - Done: Updated `BuildAgentPlanPrompt` to require explicit investigation strategy fields, including assumptions, ambiguity risks, validation strategy, stop criteria, and analytical step metadata. Strengthened planning instructions for metric definition, profiling, hypotheses, validation, contradiction checks, and preferred synthesis behavior.

- [X] T021 [Planner] Add strict JSON schema validation for plans.
  - Paths: `MindIxDb/src/Application/Services/AgentPlanner.cs`, `MindIxDb.Tests/AgentPlannerTests.cs`
  - Acceptance: Invalid step types, missing dependencies, duplicate ids, missing stop criteria, and malformed analytical fields fail fast or fall back safely.
  - Done: Added plan-level assumptions, ambiguity risks, validation strategy, and stop criteria models; updated `AgentPlanner` parsing to read analytical metadata and stop criteria; added validation for empty plans, missing stop criteria, duplicate ids, unsupported step types, missing goals, missing `metadata.analyticalPurpose`, and unknown dependencies. Invalid plans fall back to the safe fallback plan. Test-file work is deferred by user instruction.

- [X] T022 [Planner] Add plan scoring before execution.
  - Path: `MindIxDb/src/Application/Services/AgentPlanner.cs`
  - Acceptance: Plans are scored for coverage of profile, hypotheses, tests, validation, synthesis, and user intent.
  - Done: Added `AgentPlanScore` to execution plans and deterministic plan scoring in `AgentPlanner` before execution. Scoring now evaluates user intent coverage, data profiling, hypothesis coverage, SQL-backed evidence coverage, validation/stop criteria, and synthesis coverage, with strengths and weaknesses persisted in the plan snapshot.

- [X] T023 [Planner] Add clarify-or-assume policy.
  - Paths: `MindIxDb/src/Application/Services/AgentPlanner.cs`, `MindIxDb/src/Application/Services/PromptBuilder.cs`
  - Acceptance: The agent asks the user only for high-impact ambiguity; otherwise it records assumptions in state.
  - Done: Added `AgentClarificationPolicy` to execution plans, parser support in `AgentPlanner`, fallback safe assumptions, and prompt instructions requiring explicit `shouldAskUser`, high-impact ambiguities, safe assumptions, and a first `ClarifyOrAssume` step only when clarification is truly blocking.

- [ ] T024 [P] [Planner] Add planner tests for RCA, anomaly, comparison, and no-answer cases.
  - Path: `MindIxDb.Tests/AgentPlannerTests.cs`
  - Acceptance: Each case produces a valid investigation plan and does not jump directly to final answer unless the answer is already knowable.
  - Deferred: User explicitly instructed not to write tests or test code. Keep this task open for future QA/eval work.

## Phase 3: Step Execution Workflows

**Purpose**: Implement analytical workflows as behavior, not only as labels.

- [X] T030 [Execution] Split reasoning-only steps from SQL-backed steps in `AgentOrchestrator`.
  - Path: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`
  - Acceptance: `ClarifyOrAssume`, `DefineMetric`, `GenerateHypotheses`, and `SynthesizeFindings` run without generating SQL.
  - Done: Added explicit `AgentStepExecutionRoute` resolution in `AgentOrchestrator` so final, chart, reasoning-only, and SQL-backed steps are routed separately. `ClarifyOrAssume`, `DefineMetric`, and `GenerateHypotheses` use reasoning-only execution; `SynthesizeFindings` is routed as a final step and never generates SQL.

- [X] T031 [Execution] Implement `ProfileData` workflow.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/SqlGenerationTool.cs`, `MindIxDb/src/Application/Services/ResultInterpreter.cs`
  - Acceptance: Before important metric conclusions, agent checks date coverage, row counts, nulls in key fields, cardinality, and grain sanity.
  - Done: Strengthened SQL generation instructions for `ProfileData` to require compact profiling evidence instead of raw records, including row counts, date coverage/range, null/unknown buckets, duplicate-risk checks, cardinality, and grain checks relevant to the user question. Added analytical metadata to SQL tool requests and a profile-specific heuristic interpreter so profiling results are treated as data-quality evidence for later conclusions.

- [X] T032 [Execution] Implement `GenerateHypotheses` workflow.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/PromptBuilder.cs`
  - Acceptance: RCA/anomaly questions produce at least 3 plausible hypotheses when schema permits.
  - Done: Added multi-hypothesis support to `AgentStepObservation`, reasoning/observation prompt schemas, final-answer context, result parsing, and investigation-state ingestion. `GenerateHypotheses` can now return a structured `hypotheses` array with 3-5 candidate explanations instead of compressing hypotheses into one text field.

- [X] T033 [Execution] Implement `TestHypothesis` workflow.
  - Paths: `MindIxDb/src/Application/Services/SqlGenerationTool.cs`, `MindIxDb/src/Application/Services/ResultInterpreter.cs`
  - Acceptance: Every SQL query has a hypothesis id, expected evidence, and interpretation contract.
  - Done: Added hypothesis and expected-evidence extraction to SQL tool request metadata, persisted request metadata in step args, strengthened SQL-generation instructions for `TestHypothesis`, and added a hypothesis-specific heuristic interpreter that marks the hypothesis as testing and records expected evidence for downstream interpretation.

- [X] T034 [Execution] Implement `CompareSegments` workflow.
  - Paths: `MindIxDb/src/Application/Services/SqlGenerationTool.cs`, `MindIxDb/src/Application/Services/ResultInterpreter.cs`
  - Acceptance: Agent can compare periods, cohorts, segments, products, channels, or customers and identify material differences.
  - Done: Strengthened SQL-generation instructions for `CompareSegments` to require comparable segment/cohort/category rows, baseline values, absolute/percent deltas, share of total where useful, null/unknown buckets, and partial-period caveats. Added a compare-specific heuristic interpreter that treats results as comparative evidence and directs follow-up toward material differences.

- [X] T035 [Execution] Implement `InvestigateAnomaly` workflow.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/SqlGenerationTool.cs`
  - Acceptance: Workflow performs baseline, deviation, affected-slice drilldown, and candidate-cause ranking.
  - Done: Strengthened SQL-generation instructions for `InvestigateAnomaly` to require baseline value, observed value, absolute/percent deviation, affected timeframe, top affected slices, and explicit limitation evidence when baseline cannot be computed. Added anomaly-specific heuristic interpretation so results are treated as baseline/deviation/drilldown evidence.

- [X] T036 [Execution] Implement `RootCauseAnalysis` workflow.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/SqlGenerationTool.cs`, `MindIxDb/src/Application/Services/ResultInterpreter.cs`
  - Acceptance: Metric movement is decomposed into drivers such as volume, rate, price, refunds, segment mix, or funnel stage when data supports it.
  - Done: Strengthened SQL-generation instructions for `RootCauseAnalysis` to require driver-level evidence, current/baseline values, absolute and percent contribution, affected segment/dimension, and primary/secondary driver separation. Added RCA-specific heuristic interpretation so root-cause results are treated as driver evidence requiring validation.

- [X] T037 [Execution] Implement `ValidateFinding` workflow.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/ResultInterpreter.cs`
  - Acceptance: High-confidence findings require at least one robustness or contradiction check.
  - Done: Strengthened SQL-generation instructions for `ValidateFinding` to require independent robustness or contradiction checks using alternative aggregation, equivalent-period comparison, coverage checks, excluded-segment checks, or contradiction queries. Added validation-specific heuristic interpretation so validation output gates confidence and synthesis decisions.

- [X] T038 [Execution] Implement `SynthesizeFindings` workflow.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/PromptBuilder.cs`
  - Acceptance: Final answer follows analyst brief format: answer, evidence, caveats, confidence, recommended next checks.
  - Done: Strengthened final-answer prompt to require a compact analyst brief with answer, strongest evidence, material caveats, confidence, and next checks only when useful. Updated final-step observation confidence so `SynthesizeFindings` estimates confidence from prior observations, evidence, contradictions, and remaining unknowns instead of forcing `1.0`.

## Phase 4: Reflective Observer and Adaptive Replanning

**Purpose**: Make the agent choose the next step based on analytical value, not only SQL success or failure.

- [X] T040 [Observer] Redesign `AgentObserver.ObserveAsync` around information gain, contradiction risk, remaining unknowns, and confidence delta.
  - Path: `MindIxDb/src/Application/Services/AgentObserver.cs`
  - Acceptance: Observer can continue, retry, replan, finish, ask clarification, or fail with explicit analytical reason.
  - Done: Updated `AgentObserver` decision policy to calculate information gain, confidence delta, contradiction risk, confidence score, and blocking unknowns before deciding. Clarification now has a distinct `Clarify` action; high contradiction risk forces replan; answer-ready observations must satisfy confidence/evidence/contradiction checks; low-information successful steps can trigger replan when unknowns remain.

- [X] T041 [Observer] Add next-best-analysis ranking.
  - Paths: `MindIxDb/src/Application/Services/AgentObserver.cs`, `MindIxDb/src/Application/Orchestration/AgentAnalyticalModels.cs`
  - Acceptance: Next step is selected by expected uncertainty reduction, business impact, cost, and dependency readiness.
  - Done: Extended `NextBestAnalysis` with expected uncertainty reduction, dependency readiness, and priority score fields. Added observer-side ranking that scores next analyses by expected information gain, uncertainty reduction, business impact, estimated cost, and dependency readiness before selecting the replan detail.

- [X] T042 [Observer] Add contradiction resolution policy.
  - Path: `MindIxDb/src/Application/Services/AgentObserver.cs`
  - Acceptance: Agent cannot finish with high confidence while unresolved high-impact contradiction exists.
  - Done: Added open-contradiction policy to `AgentObserver`. Observed contradictions or unresolved medium/high contradictions in investigation state now force replan and block answer-ready/terminal finish decisions until resolved or dismissed.

- [X] T043 [Observer] Add stop criteria by mode.
  - Paths: `MindIxDb/src/Application/DTOs/Agent/AgentRuntimeOptions.cs`, `MindIxDb/appsettings.json`
  - Acceptance: Quick, standard, and deep investigation modes have different max steps, query budgets, confidence thresholds, and validation requirements.
  - Done: Added effective mode resolution to `AgentRuntimeOptions`, wired mode-specific max iterations and SQL query budget into `AgentOrchestrator`, added SQL query counting to run state, and updated `AgentObserver` to use mode-specific recoverable failure limits, confidence thresholds, clarification policy, and validation requirements for high-confidence finish decisions.

- [ ] T044 [P] [Tests] Add observer unit tests for continue, replan, contradiction, low information gain, clarify, and finish decisions.
  - Path: `MindIxDb.Tests/AgentObserverTests.cs`
  - Acceptance: Each decision has deterministic tests independent of LLM output.
  - Deferred: User explicitly instructed not to write tests or test code. Keep this task open for future QA/eval work.

## Phase 5: Analytical Memory

**Purpose**: Give the agent durable business context without polluting memory with unvalidated guesses.

- [X] T050 [Memory] Design memory schema in `MindIxDb/src/Domain/Entities/AnalyticalMemoryItem.cs`.
  - Categories: canonical metric, known join, business entity, caveat, validated finding, rejected assumption, user preference.
  - Acceptance: Memory item includes scope, source, confidence, validation status, timestamps, and expiration policy.
  - Done: Added `AnalyticalMemoryItem` entity with scope, project/database/user/chat context, category/key/content/value JSON, source metadata, validation status, confidence level/score, evidence ids, tags, rejection reason, timestamps, creator, and expiration policy. Registered `AnalyticalMemoryItems` in `AppDbContext` with table mapping and lookup indexes; migration generation is intentionally left for a later persistence rollout step.

- [X] T051 [Memory] Add application service interfaces.
  - Paths: `MindIxDb/src/Application/Interfaces/IAnalyticalMemoryService.cs`, `MindIxDb/src/Application/Services/AnalyticalMemoryService.cs`
  - Acceptance: Runtime can retrieve relevant memory before planning and propose memory writes after validation.
  - Done: Added `IAnalyticalMemoryService` with query/context/write-candidate contracts, memory category/status constants, and `AnalyticalMemoryService` implementation. The service retrieves relevant project/database/user/chat-scoped memory with lightweight relevance scoring and proposes controlled write candidates for canonical metrics, validated findings, and high-impact assumptions. Registered the service in DI; actual persisted writes remain scoped to T053.

- [X] T052 [Memory] Add memory retrieval to planning.
  - Paths: `MindIxDb/src/Application/Services/AgentPlanner.cs`, `MindIxDb/src/Application/Services/PromptBuilder.cs`
  - Acceptance: Planner receives canonical metrics, known joins, caveats, and prior validated findings relevant to the current project/database.
  - Done: Injected `IAnalyticalMemoryService` into `AgentPlanner`, loaded planning memory for both initial plans and replans, and passed canonical metrics, known joins, caveats, rejected assumptions, user preferences, and validated findings into `BuildAgentPlanPrompt`. Added an `ANALYTICAL MEMORY` prompt block with guardrails that memory guides planning but does not replace current evidence.

- [X] T053 [Memory] Add controlled memory writes after validated findings.
  - Paths: `MindIxDb/src/Application/Services/AgentOrchestrator.cs`, `MindIxDb/src/Application/Services/AnalyticalMemoryService.cs`
  - Acceptance: Only validated findings and explicit user preferences can be stored automatically.
  - Done: Added `CommitValidatedMemoryAsync` to persist only auto-storable validated findings or explicit user preferences. The implementation filters out proposed metrics, assumptions, low-confidence findings, findings without evidence, and findings with contradiction risk. `AgentOrchestrator` now commits analytical memory only after successful completion paths; persistence failures are isolated so missing rollout/migration state does not break an answer.

- [ ] T054 [P] [Tests] Add memory tests.
  - Path: `MindIxDb.Tests/AnalyticalMemoryServiceTests.cs`
  - Acceptance: Tests cover retrieval by scope, rejection of unvalidated findings, expiration, and conflict handling.
  - Deferred: User explicitly instructed not to write tests or test code.

## Phase 6: Evidence and Trace UX

**Purpose**: Expose useful reasoning artifacts without turning the UI into a verbose internal log.

- [X] T060 [Backend] Extend message part metadata for evidence, caveats, confidence, and presentation mode.
  - Paths: `MindIxDb/src/Application/DTOs/Message/MessagePartMetadata.cs`, `MindIxDb/src/Application/Services/AgentTraceWriter.cs`
  - Acceptance: Existing frontend remains compatible if it ignores new fields.
  - Done: Added optional `analyticalMetadata` to text/error/table/chart payloads with evidence, caveats, contradictions, remaining unknowns, confidence score/level, hypothesis data, answer readiness, and presentation mode. Extended `MessagePartMetadata.Extract` to expose the nested analytical metadata while keeping old payload fields compatible for clients that ignore unknown fields.

- [X] T061 [Frontend] Update generated/manual API models if response shape changes.
  - Paths: `MindIxDb-front/src/api/chat/models/message-part.res.ts`, `MindIxDb-front/src/api/chat/models/message.res.ts`
  - Acceptance: TypeScript models include optional analytical metadata without breaking old messages.
  - Done: Updated `message-part.res.ts` with optional analytical metadata types for payload-level `analyticalMetadata` and response-level `metadataJson.analytical`, including evidence, caveats, contradictions, remaining unknowns, confidence score/level, hypothesis fields, and presentation mode. `message.res.ts` required no shape change because analytical metadata is nested inside existing `parts`.

- [X] T062 [Frontend] Add compact evidence and caveat display to chat message rendering.
  - Paths: `MindIxDb-front/src/app/features/chat/chat/chat.component.ts`, `MindIxDb-front/src/app/features/chat/chat/chat.component.html`, `MindIxDb-front/src/app/features/chat/chat/chat.component.scss`
  - Acceptance: Final answer shows evidence, caveats, and confidence compactly; intermediate traces stay collapsed by default.
  - Done: Added chat helpers to read optional analytical metadata from `payloadJson.analyticalMetadata` or `metadataJson.analytical`, render compact confidence/evidence/caveat summaries only for visible parts, and keep collapsed trace parts hidden inside the existing analysis-step group. Added responsive summary styling without changing the table/chart contracts.

- [ ] T063 [Frontend] Add tests for analytical message rendering.
  - Path: `MindIxDb-front/src/app/features/chat/chat/chat.component.spec.ts`
  - Acceptance: Tests cover visible final evidence, collapsed trace parts, and old messages with no metadata.
  - Deferred: User explicitly instructed not to write tests or test code.

## Phase 7: Evaluation System

**Purpose**: Make quality measurable and regression-safe.

- [ ] T070 [Evals] Create eval scenario fixtures.
  - Path: `MindIxDb.Tests/Evals/Fixtures/`
  - Acceptance: Fixtures cover revenue drop, retention cohort, funnel conversion, anomaly, contradiction, and no-answer scenarios.
  - Deferred: User explicitly instructed not to write tests or test code; eval fixtures live under the test project.

- [ ] T071 [Evals] Build synthetic ground-truth datasets.
  - Path: `MindIxDb.Tests/Evals/Data/`
  - Acceptance: Each dataset has known drivers and expected findings.
  - Deferred: User explicitly instructed not to write tests or test code; eval datasets live under the test project.

- [ ] T072 [Evals] Add eval runner.
  - Path: `MindIxDb.Tests/Evals/AgentEvalRunnerTests.cs`
  - Acceptance: Runner executes scenarios and records correctness, groundedness, hypothesis coverage, contradiction handling, and confidence calibration.
  - Deferred: User explicitly instructed not to write tests or test code.

- [ ] T073 [Evals] Add prompt contract tests.
  - Path: `MindIxDb.Tests/AgentPromptContractTests.cs`
  - Acceptance: Planner, SQL generation, observation, and synthesis prompts produce parseable structured outputs under mocked LLM responses.
  - Deferred: User explicitly instructed not to write tests or test code.

- [X] T074 [P] [Evals] Add human review template.
  - Path: `MindIxDb-backend/specs/002-autonomous-analyst-agent/human-review-template.md`
  - Acceptance: Reviewers can score answer quality consistently using the quality rubric.
  - Done: Added a human review template covering intent framing, investigation planning, profiling, hypotheses, validation, contradiction handling, business reasoning, uncertainty, evidence grounding, autonomy, failure modes, decision readiness, and pass/fail gates.

## Phase 8: Release Hardening

**Purpose**: Ship safely behind gates and prove quality before broad rollout.

- [X] T080 [Release] Add feature flags for autonomous analyst behavior.
  - Path: `MindIxDb/appsettings.json`
  - Acceptance: Existing agent mode can run without autonomous analyst features; new behavior can be enabled per environment.
  - Done: Added `EnableAutonomousAnalyst`, `EnableAnalyticalMemory`, `EnableAnalyticalMessageMetadata`, and `EnableStrictValidationGates` under `AgentRuntime`. Wired `EnableAutonomousAnalyst` so the chat processor can fall back to the legacy path when disabled, `EnableAnalyticalMemory` so memory retrieval/write behavior can be disabled per environment, `EnableAnalyticalMessageMetadata` so reasoning metadata can be hidden from payloads, and `EnableStrictValidationGates` so contradiction/validation gates can be relaxed during rollout.

- [ ] T081 [Release] Add regression suite for legacy path and autonomous analyst path.
  - Paths: `MindIxDb.Tests/IntegrationTests.cs`, `MindIxDb.Tests/AgentOrchestratorTests.cs`
  - Acceptance: Feature-flag-off behavior remains stable; feature-flag-on behavior passes core evals.
  - Deferred: User explicitly instructed not to write tests or test code.

- [X] T082 [Release] Create release checklist and rollback notes.
  - Path: `MindIxDb-backend/specs/002-autonomous-analyst-agent/release-plan.md`
  - Acceptance: Checklist includes alpha, beta, production gates, metrics, and fallback.
  - Done: Expanded release plan with feature-flag controls, rollout gates for alpha/beta/production, environment fallback procedure, memory rollout condition, metadata fallback, strict validation gate handling, and release checklist items tied to the new autonomous analyst flags.

- [X] T083 [Release] Run final quality scorecard.
  - Path: `MindIxDb-backend/specs/002-autonomous-analyst-agent/release-scorecard.md`
  - Acceptance: Release cannot proceed until scorecard is filled with eval results and known limitations.
  - Done: Added release scorecard with current scope, blocked eval metrics, deferred test/eval work, known limitations, feature-flag conditions, and explicit No-Go status for beta/production until evals and regression results exist.

## Suggested Execution Order

1. Complete Phase 0 before coding. Without scenario and rubric lock, "better agent" remains unmeasurable.
2. Complete Phase 1 before changing prompts. Prompt changes without contracts will be unstable.
3. Complete Phases 2-4 together for a first useful MVP.
4. Add Phase 5 memory only after evidence validation exists, otherwise memory will store weak assumptions.
5. Add Phase 6 UX after backend metadata is stable.
6. Run Phase 7 evals continuously from MVP onward.
7. Release only through Phase 8 gates.

## MVP Scope

Minimum useful MVP:

- structured analytical contracts;
- upgraded planner;
- `ProfileData`, `GenerateHypotheses`, `TestHypothesis`, `ValidateFinding`, `SynthesizeFindings`;
- observer with information gain and contradiction handling;
- eval runner with at least 15 scenarios;
- final analyst brief format.

Not required for MVP:

- durable analytical memory;
- full frontend evidence UX;
- all advanced RCA/anomaly templates;
- broad production rollout.

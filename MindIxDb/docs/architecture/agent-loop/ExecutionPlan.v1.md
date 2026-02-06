# Execution Plan v1: ChatMessageProcessor Migration to Agent-Loop Runtime

## 1) Baseline (as-is)

### Current runtime summary
The current `ChatMessageProcessor` executes a single-pass orchestration flow per user message:
1. Persist user message (`Success`) and emit `newMessage`.
2. Persist bot container message (`Answering`) and emit `newMessage`.
3. Build orchestration prompt from intro + schema + rules + chat summary.
4. Call LLM once to obtain JSON plan (`steps`).
5. Execute steps sequentially (`MessageStep` persisted per step start/finish).
6. Emit `MessagePart` blocks incrementally (`Table`/`Chart`/`Text`/`Error`).
7. Compute final `Message.Answer`, set `Success` or `Failed`, emit `updateMessage`.

### Constraints that must remain intact
- **SignalR contract stability**: keep existing events and payload patterns (`newMessage`, `updateStatus`, `stepStarted`, `stepCompleted`, `messagePartAdded`, `updateMessage`).
- **Persistence contract stability**: continue persisting `Message`, `MessageStep`, `MessagePart`, and `TableResult` in existing semantics.
- **SQL safety invariants**: preserve `SqlGuard` behavior (single statement, SELECT/WITH only, limit enforcement).
- **Chat context requirements**: missing chat or missing `DatabaseId` remains failure path.
- **Trace/session behavior**: keep root tracing behavior and activity cleanup boundaries.

---

## 2) Target Agent Model (Stage 0)

### Formal loop definition
Adopt a looped controller runtime per bot message:

`Goal → DoneCriteria → Plan → Step → Observe → Decide → Continue/Replan/Ask/Stop → FinalCheck`

### Stage-0 loop lifecycle
1. **Initialize** execution state from incoming user message and chat context.
2. **Set Goal** from user request (text objective only).
3. **Set DoneCriteria** as typed checks that can be evaluated deterministically.
4. **Create Plan** (initial step list).
5. **Execute one active PlanStep**.
6. **Observe StepResult** (LLM-safe and audit-safe forms).
7. **ControllerDecision** selects one action:
   - `CONTINUE`
   - `REPLAN`
   - `ASK_USER`
   - `STOP`
8. Loop until decision is `STOP` or terminal safety condition is reached.
9. Run **FinalCheck** against DoneCriteria.
10. Build final answer from approved evidence model.

### Mandatory invariants
- **Invariant A: LLM never receives raw/full data**.
  - All LLM inputs are bounded summaries, metrics, and sampled previews only.
- **Invariant B: Plan mutability only through ControllerDecision**.
  - No direct in-step mutation of active plan.
- **Invariant C: PlanHistory stored as operations, not plan snapshots**.
  - Append-only op log (`add`, `replace`, `skip`, `updateExpectedOutput`, etc.).
- **Invariant D: FinalCheck never mutates plan**.
  - FinalCheck is read-only and evaluative.

---

## 3) Data Contracts (Stage 1)

Define new contracts in application orchestration layer; map persistence separately.

### Goal
- `goalId: string`
- `chatId: long`
- `messageId: Guid`
- `userPrompt: string`
- `normalizedObjective: string`
- `createdAtUtc: DateTime`
- `createdBy: string` (`system`)

**Lifecycle/ownership**
- Created once at run start.
- Immutable after creation.
- Owned by loop runtime for one bot message.

**Persistence**
- Persist as JSON in an execution-state record (new table recommended), keyed by `messageId`.

### DoneCriteria (typed, evaluatable)
- `criteriaId: string`
- `type: enum` (`HAS_SQL_RESULT`, `HAS_EXPLANATION`, `HAS_FINAL_SUMMARY`, `ANSWERED_USER_QUESTION`, `USER_INPUT_REQUIRED`, `CUSTOM_BOOLEAN`)
- `target: object` (type-specific typed payload)
- `required: bool`
- `status: enum` (`PENDING`, `SATISFIED`, `UNSATISFIED`, `BLOCKED`)
- `evaluatedAtUtc: DateTime?`
- `evidenceRefs: string[]`

**Lifecycle/ownership**
- Created at initialization; status recalculated after each step and during final check.
- Owned by controller evaluator.

**Persistence**
- Persist as JSON array in execution-state record plus final materialized status in final-check record.

### Plan
- `planId: string`
- `version: int`
- `status: enum` (`ACTIVE`, `PAUSED`, `COMPLETED`, `FAILED`, `CANCELLED`)
- `createdAtUtc: DateTime`
- `updatedAtUtc: DateTime`
- `stepOrder: string[]` (ordered step ids)
- `activeStepId: string?`

**Lifecycle/ownership**
- Initialized once, then mutated only through `ControllerDecision` + plan ops.
- Owned by loop controller.

**Persistence**
- Persist current plan JSON in execution-state record.
- Keep operation-level history in dedicated op log table (see `PlanHistoryOp`).

### PlanStep
- `stepId: string`
- `type: string` (compatible with existing handler `Type`)
- `args: object`
- `expectedOutput: object`
- `dependsOn: string[]`
- `status: enum` (`PENDING`, `RUNNING`, `SUCCESS`, `FAILED`, `SKIPPED`, `BLOCKED`)
- `attempt: int`
- `startedAtUtc: DateTime?`
- `finishedAtUtc: DateTime?`
- `failureReason: string?`

**Lifecycle/ownership**
- Created in plan generation or replanning.
- Status transitions controlled by step executor + controller.

**Persistence**
- Keep compatibility by continuing `MessageStep` persistence.
- Store enriched step metadata (`dependsOn`, `expectedOutput`, `attempt`) in execution-state JSON keyed by `stepId`.

### PlanHistoryOp
- `opId: Guid`
- `planId: string`
- `triggerStepId: string?`
- `opType: enum` (`ADD_STEP`, `REPLACE_STEP`, `SKIP_STEP`, `UPDATE_EXPECTED_OUTPUT`)
- `reasonCode: string`
- `reasonText: string`
- `payloadJson: string`
- `appliedBy: string` (`controller`)
- `createdAtUtc: DateTime`

**Lifecycle/ownership**
- Append-only log, one record per applied op.
- Owned by plan mutation service.

**Persistence**
- Dedicated DB table (`plan_history_ops`) recommended for replay and audit.

### StepResult (LLM-safe)
- `stepId: string`
- `stepType: string`
- `status: enum` (`SUCCESS`, `FAILED`, `SKIPPED`, `BLOCKED`)
- `textSummary: string?`
- `metrics: object` (rowCount, truncated, executionMs, etc.)
- `qualityFlags: string[]`
- `llmPayload: object` (safe payload only)
- `auditRef: object` (IDs for full persisted artifacts such as `tableResultId`)
- `createdAtUtc: DateTime`

**Lifecycle/ownership**
- Produced per executed step.
- Consumed by controller and final-check evaluator.

**Persistence**
- Persist compact serialized result in `MessageStep.OutputJson` (compatibility).
- Persist full agent-loop step result JSON in execution-state step-results map.

### ControllerDecision
- `decisionId: Guid`
- `stepId: string?`
- `decision: enum` (`CONTINUE`, `REPLAN`, `ASK_USER`, `STOP`)
- `reasons: string[]`
- `appliedOps: Guid[]`
- `askUserPayload: object?`
- `createdAtUtc: DateTime`

**Lifecycle/ownership**
- Exactly one decision after each Observe phase.
- Owned by controller.

**Persistence**
- Persist in new decision log table (`controller_decisions`) for replay and observability.

### FinalCheck
- `checkId: Guid`
- `planId: string`
- `status: enum` (`COMPLETE`, `PARTIAL`, `BLOCKED`)
- `criteriaResults: array`
- `missingCriteria: string[]`
- `blockingReasons: string[]`
- `evidenceDigest: object`
- `createdAtUtc: DateTime`

**Lifecycle/ownership**
- Run once per terminal loop decision.
- Owned by final-check evaluator.

**Persistence**
- Persist in dedicated table (`final_checks`) and summarize status back onto execution-state record.

---

## 4) Big Data & LLM-Safety Policy (Stage 2)

### Policy constants
- `previewRowsMax = 120`
- `autoSummaryThresholdRowCount = 1000`
- `llmCellValueMaxLength` (bounded string truncation policy)
- `llmTotalPayloadMaxBytes` (hard cap)

### Enforcement rules
1. Any table-like result sent to LLM must be transformed into `llmPayload`.
2. If `rowCount <= 1000`: include bounded preview up to 120 rows.
3. If `rowCount > 1000`: include summary-first payload; preview remains capped to 120 rows.
4. Never pass `rowsJson` full payload to LLM.

### Auto-summary rules when rowCount > 1000
Compute and persist summary block:
- rowCount total
- column list and inferred roles
- null ratios per column
- min/max for numeric/date columns
- top categories for categorical columns
- anomaly counters (outliers, missing spikes, duplicates if measurable)

### Sampling strategy
For large results build composite sample set (still bounded by 120 total rows):
- **Top sample**: first N ordered rows as returned.
- **Anomaly sample**: rows matching anomaly detectors (if available).
- **Random sample**: reproducible random sample with deterministic seed per step.
- **Extremes sample**: rows with min/max values for key numeric columns.

Allocate quota deterministically (example policy):
- top 30
- anomaly 30
- random 30
- extremes 30
If one bucket underflows, redistribute to others while preserving total ≤ 120.

### Explicit separation of data views
- **LLM sees**: `llmPayload` only (summaries, metrics, bounded samples).
- **UI stores/renders**: existing `MessagePart` payloads and `TableResult` references/previews.
- **Audit persistence**: full `TableResult` (existing), plus policy metadata and sampling manifest in execution-state/audit tables.

---

## 5) Controller Design (Stage 3)

### Deterministic HardRules (evaluated first)
HardRules must run before heuristics and optional LLM decision.

1. If current step `status=FAILED` and retry budget exhausted → `REPLAN` or `STOP` depending on criteria reachability.
2. If any required DoneCriteria is now impossible due to hard failure → `STOP` with `BLOCKED` expectation.
3. If step output violates LLM-safety policy (raw leakage detected) → mark quality flag and `REPLAN` with sanitization step.
4. If ask-user condition detected (missing required external input) → `ASK_USER`.
5. If all required DoneCriteria satisfied → `STOP` (proceed to FinalCheck).
6. If max loop iterations reached → `STOP` with partial outcome.

### Heuristic SoftRules (only when HardRules do not decide terminal action)
- If confidence/quality low (`qualityFlags` includes `LOW_CONFIDENCE`, `AMBIGUOUS_RESULT`) and criteria unmet → `REPLAN`.
- If evidence exists but answerability is high and only optional criteria remain → `CONTINUE` toward summarization/answer steps.
- Prefer minimal additional steps required to satisfy remaining required criteria.

### Optional LLM-based controller decision
- Gate behind feature flag (`AgentLoop:ControllerLlmDecisionEnabled`).
- Input limited to safe state snapshot (`Goal`, `DoneCriteria statuses`, safe step summaries, quality flags, remaining plan skeleton).
- LLM suggestion is advisory; HardRules override always.
- Persist whether decision source was `HARD_RULE`, `SOFT_RULE`, or `LLM_ADVISORY`.

### Decision enum and triggers mapping
- `CONTINUE`: last step success, no blocking flags, required criteria not yet complete.
- `REPLAN`: failed step, unmet criteria with quality issues, dependency mismatch, stale expected output.
- `ASK_USER`: missing required ambiguity resolution or external parameter.
- `STOP`: required criteria satisfied, or blocked/terminal conditions reached.

---

## 6) REPLAN Mechanics (Stage 4)

### Supported operations
- `addStep`
- `replaceStep`
- `skipStep`
- `updateExpectedOutput`

### Atomic application model
1. Controller produces `ControllerDecision(REPLAN)` with ordered op list.
2. Validate all ops against current active plan version.
3. Apply ops in one transaction:
   - update in-memory execution state
   - append `PlanHistoryOp` rows
   - bump `plan.version`
   - update `plan.updatedAtUtc`
4. Commit or rollback as a single unit.
5. Emit existing status events only; no new SignalR event types.

### PlanHistoryOp schema (required fields)
- `opId`
- `triggerStepId`
- `reason`
- `timestamp`
- `payload`

Extended required persistence fields for replay integrity:
- `planId`
- `planVersionBefore`
- `planVersionAfter`
- `opType`
- `appliedBy`

### Op semantics
- `addStep`: insert new step at deterministic position.
- `replaceStep`: replace step definition while preserving or remapping dependencies.
- `skipStep`: mark step `SKIPPED` with reason.
- `updateExpectedOutput`: modify expected-output contract for downstream validation.

---

## 7) ASK_USER Lifecycle (Stage 5)

### Question classes
- **Blocking question**: execution cannot continue without user input.
- **Non-blocking question**: execution can continue with fallback assumptions.

### Pause/resume semantics
- On blocking ask:
  - set plan status `PAUSED`
  - persist pending question payload in execution state
  - persist controller decision `ASK_USER`
  - set message runtime status equivalent to waiting state (without introducing new SignalR event type)
- On resume:
  - load execution state by `messageId/chatId`
  - append user answer to context
  - resolve pending question
  - set plan status back to `ACTIVE`
  - continue loop from next controller cycle

### Persistence required for safe resume
- execution state snapshot (goal, criteria, plan, step statuses)
- pending question payload + correlation id
- last applied plan version
- last completed step id
- decision log up to pause point

### Compatibility requirement
Use existing message and part channels for user-visible prompt content; do not require frontend event contract changes.

---

## 8) FinalCheck (Stage 6)

### Deterministic evaluator behavior
`FinalCheck` runs after terminal `STOP` decision and evaluates DoneCriteria without LLM-generated control flow.

### Allowed inputs
- `summaryTables` (safe summarized table artifacts)
- `metrics` (step metrics, counts, truncation indicators)
- `llmPayload` (safe payloads produced per step)

No direct use of raw/full row blobs for criteria evaluation logic.

### Output statuses
- `COMPLETE`: all required criteria satisfied.
- `PARTIAL`: at least one required criterion unsatisfied, but answerable subset exists.
- `BLOCKED`: required criteria unsatisfied due to unrecoverable blockers.

### Output payload
- criterion-by-criterion status
- evidence references
- blocker list
- completeness score (deterministic formula) for observability

---

## 9) Final Answer Rules (Stage 7)

### Construction pipeline
1. Build answer context from FinalCheck evidence digest.
2. Use safe textual summaries and metrics only.
3. Generate final response structure from deterministic template.
4. Persist final `Message.Answer` and emit existing `updateMessage` flow.

### Prohibition
- No reasoning over raw rows in final answer generation.
- No passing full table JSON to answer-generation LLM call.

### Required answer structure
1. **Conclusion**: direct response to user goal.
2. **Evidence**: key metrics and summarized findings.
3. **Limitations**: truncation, missing inputs, confidence constraints.
4. **Next steps**: actionable follow-up or clarifying requests.

If FinalCheck status is `BLOCKED`, conclusion must explicitly state block reason and required user action.

---

## 10) Incremental Rollout (Stage 8)

### Feature flags and defaults
- `AgentLoop:Enabled` (default `false`)
- `AgentLoop:ReplanEnabled` (default `false`)
- `AgentLoop:AskUserEnabled` (default `false`)
- `AgentLoop:FinalCheckEnabled` (default `false`)
- `AgentLoop:ControllerLlmDecisionEnabled` (default `false`)
- `AgentLoop:LlmSafetyPolicyEnabled` (default `true` once agent loop enabled)

### Enablement order
1. Shadow-mode state creation (loop artifacts persisted, no behavior switch).
2. Enable deterministic controller with `CONTINUE/STOP` only.
3. Enable `REPLAN` ops.
4. Enable `ASK_USER` pause/resume.
5. Enable FinalCheck enforcement.
6. Optionally enable LLM advisory controller.

### Backward compatibility strategy
- Preserve current single-pass path when `AgentLoop:Enabled=false`.
- Reuse existing handler contracts and SignalR events.
- Continue writing existing entities (`MessageStep`, `MessagePart`, `TableResult`) for both paths.

---

## 11) Mapping to Existing Code

### Where responsibilities plug into current flow
- `ChatMessageProcessor.HandleUserMessageAsync` remains external entrypoint.
- Existing `SaveUserMessageAsync` and bot-message container creation remain unchanged.
- Replace current one-shot planning/execution block with loop coordinator call when feature flag enabled.
- Continue invoking existing handlers (`ExecuteSql`, `BuildChart`, `Explain`, `Summarize`, `Answer`) through current resolution mechanism, but controlled by loop state.

### What remains unchanged
- SignalR event names and outward contract.
- SQL execution path and `SqlGuard` enforcement.
- Existing DTO/entity structures used by clients.
- Chat context retrieval requirements.

### What is wrapped or extended
- Prompt creation split into:
  - plan-generation prompt
  - replanning prompt (safe-state based)
  - final-answer synthesis prompt (safe evidence based)
- Step execution wrapped with observer that emits `StepResult` safe/audit forms.
- New controller component introduced to produce `ControllerDecision`.
- New persistence module for execution state, plan ops, decisions, final checks.

---

## 12) Validation & Test Strategy

### Required pre-flag test scope
1. **Contract compatibility tests**
   - Verify unchanged SignalR event names and required payload fields.
2. **Persistence tests**
   - Ensure existing tables still populated as before.
   - Ensure new execution-state tables record deterministic loop transitions.
3. **Safety tests**
   - Validate no raw/full dataset reaches LLM payload construction.
   - Validate preview limit (`<=120`) and large-result auto-summary behavior.
4. **Controller tests**
   - HardRules precedence over SoftRules and LLM advisory.
   - Decision mapping from `qualityFlags` and criteria state.
5. **Replan tests**
   - Atomic op application with rollback on invalid op.
   - Plan version increment and op log correctness.
6. **Ask-user tests**
   - Pause persistence, resume correctness, idempotent resume handling.
7. **FinalCheck tests**
   - Deterministic COMPLETE/PARTIAL/BLOCKED outcomes from fixed fixtures.

### Critical failure modes to validate
- Invalid plan ops causing inconsistent step graph.
- Resume after crash loses pending question context.
- Duplicate step execution after retry/resume race.
- Raw data leakage into LLM payload under large table outputs.
- FinalCheck mismatch with controller stop reason.

---

## 13) Risks & Edge Cases

### Invalid AI plans
- Risk: missing step fields, unsupported types, broken dependencies.
- Mitigation in plan: validation gate before activation; reject plan and enter deterministic failure/replan path.

### Missing schema
- Risk: plan generation quality degrades or fails.
- Mitigation in plan: explicit blocked criteria path with `ASK_USER`/`STOP` based on recoverability.

### Very large SQL results
- Risk: memory growth, payload overflow, unsafe LLM context.
- Mitigation in plan: strict preview cap, summary-first policy, bounded sampled payload.

### Partial failures mid-run
- Risk: persisted state diverges from user-visible parts.
- Mitigation in plan: transactional step/result persistence boundaries and replayable decision/op logs.

### Observability and replay
- Risk: inability to reconstruct decisions and state transitions.
- Mitigation in plan: append-only `PlanHistoryOp`, persisted `ControllerDecision`, and `FinalCheck` records keyed by message/plan version.

### Additional execution safety edges
- Maximum loop iteration guard to avoid infinite replan cycles.
- Idempotency keys for step start/finish persistence in retries.
- Concurrency guard to prevent parallel loop processors for same bot message.

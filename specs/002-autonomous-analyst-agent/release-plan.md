# Release Plan: Autonomous Analyst Agent

## Release Strategy

The autonomous analyst behavior should be released in stages. Do not ship it broadly after a single prompt or runtime change.

Recommended stages:

1. prototype;
2. internal alpha;
3. private beta;
4. controlled production;
5. broader production release.

## Stage 1: Prototype

Goal:

- prove that the reasoning loop works on controlled scenarios.

Scope:

- structured analytical models;
- upgraded planner;
- basic hypothesis ledger;
- basic information-gain observer;
- final analyst brief.

Exit criteria:

- 10-15 synthetic scenarios pass manually;
- no high-confidence unsupported answers;
- traces show frame, plan, hypothesis, evidence, reflection, synthesis.

## Stage 2: Internal Alpha

Goal:

- validate behavior with internal users and real schemas.

Scope:

- RCA, anomaly, comparison, and no-answer workflows;
- validation checks;
- initial eval runner;
- compact trace metadata.

Exit criteria:

- 30 golden scenarios exist;
- answer correctness >= 70%;
- groundedness >= 85%;
- human review average >= 3.5/5;
- critical failure modes documented.

## Stage 3: Private Beta

Goal:

- test the agent against real recurring analytical questions from a small user group.

Scope:

- feature flag enabled for selected users or projects;
- telemetry for step counts, replan reasons, clarification rate, and final confidence;
- feedback collection for usefulness and wrong-answer cases.

Exit criteria:

- beta users confirm usefulness >= 4/5;
- no repeated critical wrong-confidence incidents;
- top failure modes have owners and fixes;
- release-scorecard is filled.

## Stage 4: Controlled Production

Goal:

- expand to supported use cases with controlled risk.

Scope:

- supported scenario list is explicit;
- unsupported scenarios get safe limitations;
- feature flag remains available;
- regression suite runs before release.

Exit criteria:

- production gate from `evals-and-metrics.md` is met;
- rollback path tested;
- known limitations documented in release notes.

## Stage 5: Broader Release

Goal:

- make autonomous analyst behavior the default for supported analytical questions.

Scope:

- default mode for selected projects/workspaces;
- continued eval expansion;
- memory and user-preference improvements;
- periodic quality review.

Exit criteria:

- quality metrics remain stable for multiple release cycles;
- support issues do not show repeated analytical failure patterns;
- roadmap for next analytical workflows is prioritized.

## Rollback Plan

Required controls:

- keep `AgentRuntime:UseAgent` feature flag;
- keep `AgentRuntime:EnableAutonomousAnalyst` as the main rollback switch for the new reasoning runtime;
- keep `AgentRuntime:EnableAnalyticalMemory` off until the persistence rollout and migration are complete;
- keep `AgentRuntime:EnableAnalyticalMessageMetadata` optional so old clients can ignore reasoning metadata;
- keep `AgentRuntime:EnableStrictValidationGates` available for staged rollout tuning;
- preserve legacy behavior while new mode is validated;
- do not migrate final answer format in a way that breaks existing clients;
- keep new metadata optional for frontend.

Rollback trigger examples:

- critical wrong answer with high confidence;
- repeated unsupported claims;
- severe latency/cost increase in standard mode;
- frontend cannot render messages correctly;
- eval regression above allowed threshold.

## Release Checklist

Before any beta or production release:

- [ ] Feature flags are documented.
- [ ] `EnableAutonomousAnalyst=false` fallback has been manually checked in the target environment.
- [ ] `EnableAnalyticalMemory` is enabled only after the `analytical_memory_items` table exists.
- [ ] `EnableAnalyticalMessageMetadata=false` still returns renderable messages.
- [ ] `EnableStrictValidationGates=true` is used for production unless an explicit rollout exception is approved.
- [ ] Supported scenarios are listed.
- [ ] Unsupported scenarios have safe behavior.
- [ ] Golden eval suite has been run.
- [ ] Human review has been completed.
- [ ] Known limitations are documented.
- [ ] Rollback path is tested.
- [ ] Frontend renders old and new messages.
- [ ] Final answers show evidence, caveats, and confidence.
- [ ] High-confidence answers require validated evidence.
- [ ] Contradictions block high-confidence finalization.
- [ ] No-answer cases are handled without hallucinated causes.

## Rollout Gates

Alpha gate:

- Feature flags can be toggled without code changes.
- At least 10 manual review scenarios have been completed.
- No critical unsupported high-confidence claim is open.
- The human review template is filled for every alpha scenario.

Beta gate:

- At least 30 review scenarios cover revenue drop, retention cohort, funnel conversion, anomaly, contradiction, and no-answer behavior.
- Human review average is at least 3.5/5.
- Groundedness is at least 85%.
- Known limitations and unsupported scenarios are documented.
- Rollback owner and rollback command/config are documented for the environment.

Production gate:

- Human review average is at least 4/5 on supported scenarios.
- No severe confidence-calibration issue remains open.
- Contradiction and no-answer scenarios pass review.
- Legacy fallback remains available.
- Release scorecard is complete and approved.

## Fallback Procedure

Use the smallest fallback that removes the observed risk:

1. Disable memory only: set `AgentRuntime:EnableAnalyticalMemory=false`.
2. Hide reasoning metadata only: set `AgentRuntime:EnableAnalyticalMessageMetadata=false`.
3. Relax strict gates only for a controlled environment: set `AgentRuntime:EnableStrictValidationGates=false`.
4. Disable the autonomous analyst runtime: set `AgentRuntime:EnableAutonomousAnalyst=false`.
5. Disable agent runtime entirely: set `AgentRuntime:UseAgent=false`.

Do not delete memory records or alter persisted messages as a rollback step unless a separate data-fix plan exists.

## Release Scorecard Template

Create `release-scorecard.md` before each major rollout.

Template:

```markdown
# Release Scorecard

## Release Candidate

- Version:
- Date:
- Owner:
- Scope:

## Eval Results

- Answer correctness:
- Groundedness:
- Hypothesis coverage:
- Evidence quality:
- Contradiction detection:
- No-answer discipline:
- Uncertainty calibration:
- Human review average:

## Known Limitations

- ...

## Go / No-Go Decision

- Decision:
- Approver:
- Reason:
```

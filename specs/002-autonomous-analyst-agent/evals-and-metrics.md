# Evals and Metrics

## Principle

A top-tier autonomous analyst cannot be judged by demo quality. It must be evaluated against repeatable scenarios, known ground truth, and human review.

The eval system should measure reasoning behavior, not only final answer text.

## Eval Scenario Categories

| Category | Purpose | Example |
| --- | --- | --- |
| Metric definition | Checks whether the agent defines formula, grain, filters, and timeframe. | "What was revenue last quarter?" |
| Trend analysis | Checks period-over-period reasoning. | "How did active users change this month?" |
| Comparative analysis | Checks segment/cohort/product/channel comparison. | "Which customer segment grew fastest?" |
| Root-cause analysis | Checks driver decomposition. | "Why did revenue drop in April?" |
| Anomaly investigation | Checks baseline, deviation, drilldown, and candidate causes. | "Why did orders spike yesterday?" |
| Contradiction handling | Checks whether the agent detects conflicting evidence. | "Revenue fell but order count rose." |
| No-answer behavior | Checks whether the agent refuses strong claims when data is insufficient. | "Why did churn increase?" with no churn data. |
| Ambiguity handling | Checks clarify-or-assume discipline. | "Show me growth." |
| Memory behavior | Checks correct reuse of canonical metrics and caveats. | "Use our usual ARR definition." |

## Golden Scenario Requirements

Each golden scenario should include:

- user question;
- dataset or mocked data source;
- schema summary;
- expected investigation plan characteristics;
- expected hypotheses;
- expected evidence checks;
- expected final conclusion;
- allowed caveats;
- confidence expectation;
- forbidden behavior.

## Automated Metrics

| Metric | Definition | Release Target |
| --- | --- | --- |
| Answer correctness | Final answer matches ground truth or expert answer. | >= 80% on supported golden scenarios. |
| Groundedness | Major claims are tied to evidence or assumptions. | >= 90% of major claims grounded. |
| Hypothesis coverage | Agent considers plausible alternative explanations. | >= 3 hypotheses for RCA/anomaly when schema permits. |
| Evidence relevance | Evidence directly tests the intended hypothesis. | >= 4/5 average review score. |
| Contradiction detection | Agent identifies conflicting evidence. | >= 75% of contradiction scenarios. |
| Uncertainty calibration | Confidence matches evidence strength. | High confidence only with validated evidence. |
| Clarification discipline | Agent asks only when ambiguity materially affects answer. | <= 15% unnecessary clarifications. |
| No-answer discipline | Agent avoids unsupported claims. | >= 90% on no-answer cases. |
| Next-best-analysis quality | Recommended next check reduces uncertainty or increases business value. | >= 4/5 review score. |
| Regression stability | New changes do not break prior golden scenarios. | 0 critical regressions before release. |

## Human Review Rubric

Human reviewers should score each run from 1 to 5.

### Correctness

- 5: Correct conclusion and correct key drivers.
- 3: Mostly correct but missing an important caveat or driver.
- 1: Wrong conclusion or misleading interpretation.

### Groundedness

- 5: Every important claim is tied to evidence.
- 3: Most claims grounded, but some claims are unsupported.
- 1: Final answer is mostly narrative without evidence.

### Analytical Depth

- 5: Agent considered plausible alternatives and tested them.
- 3: Agent performed some decomposition but missed obvious alternatives.
- 1: Agent ran a single query and answered.

### Contradiction Handling

- 5: Agent detects and resolves or discloses contradictions.
- 3: Agent notices some inconsistency but does not fully resolve it.
- 1: Agent ignores conflicting evidence.

### Uncertainty Handling

- 5: Confidence is calibrated and caveats are specific.
- 3: Caveats exist but are generic or incomplete.
- 1: Agent overstates confidence or hides uncertainty.

### Business Usefulness

- 5: Answer is directly useful for a decision.
- 3: Answer is informative but requires more analyst work.
- 1: Answer is technically correct but not decision-useful.

## Test Layers

### Unit Tests

Target files:

- `MindIxDb.Tests/AgentAnalyticalModelTests.cs`
- `MindIxDb.Tests/AgentPlannerTests.cs`
- `MindIxDb.Tests/AgentObserverTests.cs`
- `MindIxDb.Tests/ResultInterpreterTests.cs`
- `MindIxDb.Tests/AnalyticalMemoryServiceTests.cs`

Must cover:

- structured model validation;
- hypothesis status transitions;
- planner parse/validation failures;
- observer decision rules;
- contradiction and confidence logic;
- memory read/write policy.

### Integration Tests

Target files:

- `MindIxDb.Tests/IntegrationTests.cs`
- `MindIxDb.Tests/AgentOrchestratorTests.cs`

Must cover:

- feature flag off;
- feature flag on;
- multi-step investigation;
- replan due to contradiction;
- high-impact clarification;
- no-answer when data is insufficient;
- final answer with evidence/caveats/confidence.

### Eval Runner

Target path:

- `MindIxDb.Tests/Evals/AgentEvalRunnerTests.cs`

Expected output per scenario:

- scenario id;
- pass/fail;
- correctness score;
- groundedness score;
- hypothesis coverage score;
- contradiction handling score;
- uncertainty calibration score;
- final confidence;
- reason for failure.

## Quality Gates

### MVP Gate

Minimum before internal alpha:

- planner contract tests pass;
- observer unit tests pass;
- at least 15 golden scenarios;
- no high-confidence answer without evidence;
- analyst brief format implemented.

### Beta Gate

Minimum before private beta:

- at least 30 golden scenarios;
- answer correctness >= 70%;
- groundedness >= 85%;
- no-answer discipline >= 85%;
- contradiction detection >= 60%;
- known limitations documented.

### Production Gate

Minimum before broader release:

- answer correctness >= 80%;
- groundedness >= 90%;
- contradiction detection >= 75%;
- no critical regressions against previous release;
- human review average >= 4/5 for supported scenarios;
- feature flag and rollback path confirmed.


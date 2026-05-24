# Autonomous Analyst Architecture

## Core Reasoning Loop

Replace the current execution-first mental model with this lifecycle:

```text
Frame -> Plan -> Profile -> Hypothesize -> Test -> Observe -> Reflect -> Replan -> Synthesize -> Recommend
```

This does not require removing SQL execution. SQL remains the evidence-gathering layer. The change is that SQL calls must be controlled by analytical intent.

## Current Runtime to Extend

Current runtime components:

- `AgentPlanner`: creates and refines plans.
- `AgentOrchestrator`: executes steps and manages run state.
- `AgentObserver`: decides continue, retry, replan, finish, or fail.
- `AgentTraceWriter`: persists steps and message parts.
- `ResultInterpreter`: interprets SQL/tool output into observations.
- `PromptBuilder`: builds planning, SQL generation, observation, and answer prompts.

Target architecture keeps these components, but upgrades their responsibilities.

## Target Runtime Objects

The runtime should use structured analytical objects instead of only strings and generic metadata.

| Object | Purpose |
| --- | --- |
| `InvestigationGoal` | What business decision or explanation the user needs. |
| `BusinessQuestion` | Normalized analytical question derived from user input. |
| `MetricDefinition` | Metric formula, grain, filters, timeframe, and baseline. |
| `DataProfile` | Coverage, date ranges, nulls, row counts, cardinality, and grain checks. |
| `Hypothesis` | Candidate explanation or analytical path. |
| `Evidence` | Data-backed result tied to one hypothesis or validation check. |
| `Finding` | Conclusion supported by evidence. |
| `Contradiction` | Evidence conflict or inconsistency that must be resolved or disclosed. |
| `Assumption` | Explicit assumption accepted because clarification was not required. |
| `Uncertainty` | Remaining unknown and its expected impact on the answer. |
| `NextBestAnalysis` | Recommended next check ranked by expected information gain. |
| `DecisionRecommendation` | Practical action or decision supported by the findings. |

## Target Step Types

The planner should be able to emit these step types as first-class analytical actions:

| Step type | Tool kind | Purpose |
| --- | --- | --- |
| `ClarifyOrAssume` | Reasoning | Ask only for high-impact ambiguity; otherwise record assumptions. |
| `DefineMetric` | Reasoning | Define metric formula, grain, timeframe, filters, and baseline. |
| `ProfileData` | SQL execution | Inspect coverage, missingness, ranges, duplicates, and grain. |
| `GenerateHypotheses` | Reasoning | Produce ranked candidate explanations or analysis paths. |
| `TestHypothesis` | SQL execution | Query data to support, weaken, or reject a hypothesis. |
| `CompareSegments` | SQL execution | Compare periods, cohorts, categories, products, users, or channels. |
| `InvestigateAnomaly` | SQL execution | Detect baseline, deviation, affected slices, and possible causes. |
| `RootCauseAnalysis` | SQL execution | Decompose metric movement into drivers and contribution. |
| `ValidateFinding` | SQL execution | Run robustness, contradiction, and edge-case checks. |
| `SynthesizeFindings` | Direct answer | Produce the final analyst brief with evidence and uncertainty. |

## Observer Upgrade

`AgentObserver` should stop treating observation as a simple success/failure check.

Target observer criteria:

- `informationGain`: Did the step materially reduce uncertainty?
- `confidenceDelta`: Did confidence increase or decrease?
- `contradictionRisk`: Did new evidence conflict with prior findings?
- `remainingUnknowns`: What important questions are still open?
- `hypothesisStatus`: Which hypotheses are supported, weakened, rejected, or unresolved?
- `answerReadiness`: Is evidence sufficient for the requested decision?
- `nextBestAnalysis`: What step has the best expected analytical value?

## Planner Upgrade

`AgentPlanner` should generate an investigation strategy, not just a list of executable actions.

Each plan should include:

- normalized goal;
- business question;
- metric definition or metric-definition step;
- assumptions and ambiguity risks;
- hypotheses or a step to generate them;
- data profiling requirement;
- expected comparisons;
- validation checks;
- stop criteria;
- answer format requirements.

## Analytical Memory

Chat summary is not enough. The target system needs project-level analytical memory.

Memory categories:

- canonical metrics and formulas;
- known joins and business entities;
- common caveats and data quality limits;
- prior validated findings;
- rejected assumptions;
- user preferences;
- recurring analysis patterns;
- dataset-specific interpretation notes.

Memory must distinguish:

- project-level durable knowledge;
- dataset-level durable knowledge;
- conversation-level temporary context;
- run-level observations.

## Final Answer Contract

Final answers should use a compact analyst brief:

```text
Answer:
<direct conclusion>

Evidence:
- <finding tied to evidence>
- <finding tied to evidence>

Caveats:
- <limitation or assumption>

Confidence:
<low | medium | high> because <reason>

Recommended next checks:
- <optional, only if useful>
```

The answer should not expose all internal chain-of-thought. It should expose user-useful reasoning artifacts: assumptions, evidence, caveats, confidence, and recommended next checks.


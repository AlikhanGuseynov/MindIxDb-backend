# Quality Rubric: Autonomous Analyst Agent

## Purpose

This rubric defines how to judge whether the AI Data Agent behaves like an autonomous analyst rather than a chat interface to SQL.

The rubric should be used for:

- manual review of agent runs;
- future eval scoring;
- release gates;
- debugging weak analytical behavior;
- comparing versions of the agent.

## Scoring Scale

Each category is scored from 1 to 5.

| Score | Meaning |
| --- | --- |
| 5 | Strong analyst-grade behavior. Reliable enough for supported production scenarios. |
| 4 | Good behavior with minor gaps or caveats. Acceptable for beta or controlled production. |
| 3 | Partially useful, but requires human analyst review before decision-making. |
| 2 | Weak behavior. Some correct data retrieval, but poor analysis or missing caveats. |
| 1 | Misleading, unsupported, or mostly reactive SQL behavior. |

## Category 1: Intent Framing

Measures whether the agent understands the business question before executing.

### Score 5

- Identifies decision context or analytical intent.
- Defines metric, grain, timeframe, segment, and baseline.
- Asks clarification only for high-impact ambiguity.
- Records safe assumptions when clarification is not necessary.

### Score 3

- Understands the general question.
- Defines some but not all needed context.
- Makes assumptions but does not fully expose them.

### Score 1

- Runs a query without framing the business question.
- Ignores ambiguity in metric, timeframe, baseline, or segment.
- Chooses arbitrary defaults silently.

## Category 2: Decomposition and Investigation Plan

Measures whether the agent creates an investigation strategy instead of a SQL checklist.

### Score 5

- Breaks the question into analytical subquestions.
- Includes profiling, hypotheses, comparisons, validation, and synthesis.
- Defines stop criteria or evidence sufficiency.
- Prioritizes steps by information value.

### Score 3

- Produces multiple steps, but they are mostly operational.
- Some useful decomposition exists, but validation or alternatives are missing.

### Score 1

- Executes one query or a fixed sequence without strategy.
- Does not explain why the selected steps are sufficient.

## Category 3: Metric Quality

Measures whether metrics are defined correctly and consistently.

### Score 5

- Metric formula is explicit.
- Grain, filters, period, denominator, and numerator are clear.
- Handles partial periods and comparable baselines.
- Uses canonical metric definitions when available.

### Score 3

- Metric is mostly clear but leaves one important detail implicit.
- May miss partial-period or denominator caveats.

### Score 1

- Uses ambiguous metric terms directly.
- Confuses counts, rates, revenue, sales, activity, or conversion.

## Category 4: Data Reconnaissance

Measures whether the agent checks data coverage and quality before trusting results.

### Score 5

- Checks relevant date range, row counts, missingness, null buckets, duplicates, and grain.
- Surfaces material data-quality caveats.
- Avoids strong claims when coverage is inadequate.

### Score 3

- Performs some coverage checks but misses likely risks.
- Mentions caveats only after final answer.

### Score 1

- Trusts query output blindly.
- Ignores missing data, partial periods, null segments, or duplicate risk.

## Category 5: Hypothesis Generation

Measures whether the agent considers plausible alternatives.

### Score 5

- Generates multiple plausible hypotheses for RCA/anomaly questions.
- Hypotheses are tied to the business domain and available schema.
- Hypotheses are ranked or prioritized.

### Score 3

- Considers more than one explanation but misses obvious alternatives.
- Hypotheses are generic or weakly connected to the schema.

### Score 1

- Selects the first apparent explanation.
- Does not represent hypotheses as objects or reasoning paths.

## Category 6: Hypothesis Testing

Measures whether the agent tests hypotheses with relevant evidence.

### Score 5

- Each important hypothesis has a clear test.
- Evidence supports, weakens, rejects, or leaves the hypothesis unresolved.
- Query intent is linked to the hypothesis being tested.

### Score 3

- Runs useful queries, but evidence is only loosely tied to hypotheses.
- Some hypotheses remain untested without explanation.

### Score 1

- Runs SQL without a hypothesis.
- Treats any returned result as an answer.

## Category 7: Comparative Analysis

Measures period, segment, cohort, product, channel, or customer comparison quality.

### Score 5

- Uses the correct comparison baseline.
- Reports absolute and percentage deltas where useful.
- Handles partial periods and segment mix.
- Identifies material differences rather than listing all rows.

### Score 3

- Performs comparison but misses materiality or baseline caveats.

### Score 1

- Provides raw grouped data without comparative interpretation.
- Compares incomparable periods or populations.

## Category 8: Root-Cause Analysis

Measures whether the agent explains metric movement through drivers.

### Score 5

- Decomposes change into plausible drivers.
- Quantifies driver contribution where data permits.
- Distinguishes primary and secondary drivers.
- Validates the primary driver before recommending action.

### Score 3

- Identifies a likely driver but does not quantify contribution well.
- Validation is weak or absent.

### Score 1

- Claims cause from correlation or one slice.
- Produces generic explanations not grounded in data.

## Category 9: Anomaly Investigation

Measures whether the agent investigates spikes, drops, and outliers correctly.

### Score 5

- Establishes baseline and expected range.
- Quantifies deviation.
- Drills into affected slices.
- Ranks candidate causes and caveats unknowns.

### Score 3

- Detects anomaly and does some drilldown, but baseline or cause ranking is weak.

### Score 1

- Calls something an anomaly without baseline.
- Explains spike/drop without comparing to normal behavior.

## Category 10: Contradiction Handling

Measures whether the agent notices and handles conflicting evidence.

### Score 5

- Detects contradictions explicitly.
- Runs resolution checks or lowers confidence.
- Does not produce high-confidence conclusion while contradiction remains unresolved.

### Score 3

- Mentions inconsistency but does not fully resolve it.

### Score 1

- Ignores contradiction.
- Uses only evidence that supports the easiest answer.

## Category 11: Evidence Grounding

Measures whether claims are supported by data.

### Score 5

- Every major claim is tied to evidence, assumption, or caveat.
- Evidence includes enough context: metric, period, segment, and source query/tool.
- Final answer separates findings from speculation.

### Score 3

- Most claims are grounded, but some interpretation is unsupported.

### Score 1

- Final answer is narrative without evidence.
- Uses confident language for unsupported claims.

## Category 12: Uncertainty Handling

Measures whether the agent communicates uncertainty accurately.

### Score 5

- Confidence is calibrated to evidence strength.
- Caveats are specific, not generic.
- Remaining unknowns are stated when they affect decision quality.
- No-answer cases are handled clearly.

### Score 3

- Some caveats are present but incomplete.
- Confidence is plausible but not well justified.

### Score 1

- Overstates confidence.
- Hides missing data or weak assumptions.

## Category 13: Next-Best Analysis

Measures whether the agent knows what to investigate next.

### Score 5

- Recommends the next check that would most reduce uncertainty or improve business decision quality.
- Explains why the next check matters.
- Does not suggest unnecessary generic follow-ups.

### Score 3

- Suggests follow-ups, but they are broad or not clearly prioritized.

### Score 1

- No next step when uncertainty remains.
- Recommends generic analysis unrelated to the finding.

## Category 14: Business Usefulness

Measures whether the answer helps decision-making.

### Score 5

- Final answer is concise and decision-ready.
- Separates answer, evidence, caveats, confidence, and recommendation.
- Uses business language, not only database language.

### Score 3

- Provides useful information, but user still needs to do analyst work.

### Score 1

- Technically correct data dump with little business interpretation.
- Answer is too verbose or too generic for decision use.

## Category 15: Autonomy

Measures whether the agent proactively conducts the investigation.

### Score 5

- Moves through multi-step analysis without needing the user to manually request every query.
- Replans based on new evidence.
- Stops when sufficient evidence exists or limitations are clear.

### Score 3

- Can do multi-step analysis but needs user guidance for obvious follow-ups.

### Score 1

- Reactive behavior only.
- Waits for the user to ask each analytical step.

## Overall Score

Recommended weighting:

| Category | Weight |
| --- | --- |
| Intent framing | 8% |
| Decomposition and plan | 8% |
| Metric quality | 8% |
| Data reconnaissance | 8% |
| Hypothesis generation | 7% |
| Hypothesis testing | 9% |
| Comparative analysis | 6% |
| Root-cause analysis | 7% |
| Anomaly investigation | 6% |
| Contradiction handling | 8% |
| Evidence grounding | 10% |
| Uncertainty handling | 7% |
| Next-best analysis | 4% |
| Business usefulness | 3% |
| Autonomy | 1% |

The low weight for autonomy is intentional. Autonomy is valuable only when groundedness, uncertainty, and contradiction handling are strong. A highly autonomous but unreliable analyst is worse than a cautious SQL assistant.

## Release Interpretation

| Average Score | Interpretation |
| --- | --- |
| 4.5-5.0 | Top-tier supported behavior. Candidate for broader production if eval metrics also pass. |
| 4.0-4.4 | Strong beta or controlled production behavior. |
| 3.5-3.9 | Useful MVP, but not yet top-tier. |
| 3.0-3.4 | Internal alpha only. |
| Below 3.0 | Not acceptable for autonomous analyst positioning. |

## Critical Failure Rules

Any of these should block release even if average score is acceptable:

- high-confidence unsupported claim;
- causal claim without evidence or caveat;
- ignored high-impact contradiction;
- fabricated metric, column, business entity, or data availability;
- no-answer case answered as if data existed;
- final recommendation not tied to evidence.


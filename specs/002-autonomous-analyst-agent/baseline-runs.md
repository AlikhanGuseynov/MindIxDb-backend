# Baseline Runs: Current Agent Behavior

## Scope

This document captures the baseline for the current `AgentRuntime:UseAgent=true` behavior before the autonomous analyst upgrade.

The entries below are code-inspection baseline profiles, not live production runs. They are based on the current runtime behavior in:

- `MindIxDb/src/Application/Services/AgentOrchestrator.cs`
- `MindIxDb/src/Application/Services/AgentPlanner.cs`
- `MindIxDb/src/Application/Services/AgentObserver.cs`
- `MindIxDb/src/Application/Services/AgentTraceWriter.cs`
- `MindIxDb/src/Application/Services/ResultInterpreter.cs`
- `MindIxDb/src/Application/Services/SqlGenerationTool.cs`

Reason for this baseline method: no real chat run history or controlled test database was provided. As team lead decision, these profiles are accepted as the initial baseline for planning. They must be replaced or supplemented with live eval results once a controlled dataset exists.

## Baseline Summary

The current agent already has an iterative runtime and early analytical fields. The main weakness is that most analytical behavior is still prompt-dependent and SQL-centered. The agent can recover from failures and can record observations, but it does not yet enforce analyst-grade investigation quality through structured hypotheses, evidence validation, contradiction policy, or calibrated uncertainty.

## Current Runtime Pattern

```text
Create plan -> select next step -> execute reasoning/chart/SQL/direct answer -> interpret result -> observe -> continue/retry/replan/finish -> publish answer
```

The target runtime should become:

```text
Frame -> Plan -> Profile -> Hypothesize -> Test -> Observe -> Reflect -> Replan -> Synthesize -> Recommend
```

## Baseline Profiles

### B001: Simple Metric Lookup

- User question: "What was total revenue last month?"
- Expected current plan: `DefineMetric` or `TestHypothesis` plus SQL-backed aggregation, then `Answer` or `SynthesizeFindings`.
- SQL/tools used: one aggregate SQL query over the likely revenue table.
- Final answer behavior: likely gives total value and possibly a short explanation.
- Failure mode: metric definition may be implicit; refunds, paid status, currency, and date timezone may not be validated.
- Missing analytical behavior: explicit `MetricDefinition`, data coverage check, caveats about revenue formula.

### B002: Simple Count Lookup

- User question: "How many new users did we get this week?"
- Expected current plan: SQL aggregation by created date, then final answer.
- SQL/tools used: one count query.
- Final answer behavior: returns a count.
- Failure mode: may not clarify week boundary or timezone.
- Missing analytical behavior: timeframe assumption, user definition, duplicate/account filtering.

### B003: Trend Over Time

- User question: "Show daily orders for the last 30 days."
- Expected current plan: SQL grouped by day, optional `BuildChart`, then answer.
- SQL/tools used: grouped SQL plus chart if user explicitly asks for visual output.
- Final answer behavior: table or chart artifact may be promoted if requested.
- Failure mode: limited trend interpretation if no explicit analytical question is asked.
- Missing analytical behavior: trend summary, outlier flags, missing-date profile.

### B004: Period Comparison

- User question: "Compare revenue this month vs last month."
- Expected current plan: SQL comparison, possibly one query with grouped periods.
- SQL/tools used: period aggregation query.
- Final answer behavior: gives current, previous, and delta if SQL generation includes it.
- Failure mode: may not decompose delta into drivers.
- Missing analytical behavior: baseline definition, driver decomposition, validation against partial current month.

### B005: Segment Comparison

- User question: "Which customer segment generated the most revenue?"
- Expected current plan: SQL group by segment and sum revenue.
- SQL/tools used: segment aggregation.
- Final answer behavior: names top segment.
- Failure mode: may not check null/unknown segment share.
- Missing analytical behavior: segment coverage, materiality threshold, confidence caveat.

### B006: Product Ranking

- User question: "Top 10 products by sales."
- Expected current plan: SQL grouped by product with limit.
- SQL/tools used: rank query.
- Final answer behavior: table artifact and brief text.
- Failure mode: sales may mean revenue, units, or orders.
- Missing analytical behavior: clarify-or-assume policy for ambiguous metric.

### B007: Cohort Retention

- User question: "What is retention for users acquired in January?"
- Expected current plan: SQL if schema is obvious; otherwise fallback or weak generated query.
- SQL/tools used: cohort query against users/events/orders if available.
- Final answer behavior: may produce a number or fail/replan.
- Failure mode: retention definition is likely implicit or wrong.
- Missing analytical behavior: `DefineMetric`, event definition, cohort grain, denominator validation.

### B008: Funnel Conversion

- User question: "Where are users dropping in the signup funnel?"
- Expected current plan: SQL against events if schema exposes funnel stages.
- SQL/tools used: counts by event/stage.
- Final answer behavior: identifies lowest conversion stage if query succeeds.
- Failure mode: funnel stage order may not be known.
- Missing analytical behavior: business process model, stage ordering, contradiction checks.

### B009: Revenue Drop RCA

- User question: "Why did revenue drop in April?"
- Expected current plan: one or more SQL steps and final answer.
- SQL/tools used: likely revenue by day/segment/product.
- Final answer behavior: may infer a cause from whichever query ran.
- Failure mode: can answer from a single slice without testing alternatives.
- Missing analytical behavior: hypothesis ledger, driver decomposition, validation, uncertainty discipline.

### B010: Order Spike Anomaly

- User question: "Why did orders spike yesterday?"
- Expected current plan: SQL around yesterday and nearby dates.
- SQL/tools used: count by day and maybe by segment/product.
- Final answer behavior: may state affected segment if query includes it.
- Failure mode: anomaly baseline may be weak or absent.
- Missing analytical behavior: baseline definition, deviation score, affected-slice drilldown, candidate-cause ranking.

### B011: Churn Increase RCA

- User question: "Why did churn increase last quarter?"
- Expected current plan: SQL if churn fields exist; otherwise replan or weak answer.
- SQL/tools used: churn count/rate query.
- Final answer behavior: may compute churn but not explain drivers.
- Failure mode: churn definition may be missing.
- Missing analytical behavior: metric definition, cohort/customer-type decomposition, no-answer behavior if churn data absent.

### B012: Refund Impact

- User question: "Are refunds causing the revenue decline?"
- Expected current plan: SQL over refunds and revenue.
- SQL/tools used: compare refunds to revenue decline.
- Final answer behavior: may answer yes/no if both tables available.
- Failure mode: may not compare contribution size.
- Missing analytical behavior: contribution analysis, alternative hypotheses, confidence calibration.

### B013: Contradictory Metrics

- User question: "Revenue is down but order count is up. What happened?"
- Expected current plan: SQL for revenue, order count, and possibly average order value.
- SQL/tools used: aggregate comparison.
- Final answer behavior: may identify AOV decline if query is generated well.
- Failure mode: contradiction handling is not guaranteed.
- Missing analytical behavior: explicit contradiction object, forced resolution before high-confidence answer.

### B014: Missing Data / No-Answer

- User question: "Why did customer satisfaction decrease?"
- Expected current plan: SQL over available schema if satisfaction table exists; otherwise fallback.
- SQL/tools used: possibly none or irrelevant query if schema lacks satisfaction data.
- Final answer behavior: may produce cautious text or fail.
- Failure mode: risk of unsupported explanation if no satisfaction data exists.
- Missing analytical behavior: no-answer discipline, explicit data insufficiency reason.

### B015: Ambiguous Growth Question

- User question: "How is growth?"
- Expected current plan: fallback or broad SQL query.
- SQL/tools used: likely arbitrary growth metric chosen by LLM.
- Final answer behavior: may answer using whatever metric is easiest.
- Failure mode: high ambiguity.
- Missing analytical behavior: high-impact clarification or explicit assumptions for metric/timeframe.

### B016: Explicit Chart Request

- User question: "Plot revenue by week for this quarter."
- Expected current plan: SQL grouped by week plus `BuildChart`.
- SQL/tools used: SQL, dataset descriptor extraction, chart handler.
- Final answer behavior: chart is visible because chart was explicitly requested.
- Failure mode: chart args may reference invalid columns and require recovery.
- Missing analytical behavior: trend interpretation and caveats about partial weeks.

### B017: Table Request

- User question: "Give me a table of the top customers by spend."
- Expected current plan: SQL rank query and final answer.
- SQL/tools used: SQL with result table artifact.
- Final answer behavior: table promoted if table explicitly requested.
- Failure mode: spend definition may be implicit.
- Missing analytical behavior: metric definition, customer entity definition, exclusion caveats.

### B018: Empty Result Recovery

- User question: "Show orders from a segment that has no rows."
- Expected current plan: SQL returns empty; observer may retry/replan if interpretation recommends it.
- SQL/tools used: SQL query, observation, possible replan.
- Final answer behavior: may recover or return bounded inability.
- Failure mode: recovery is based more on execution outcome than analytical next-best step.
- Missing analytical behavior: segment existence check, candidate alternative filters, explicit unknowns.

### B019: SQL Generation Failure

- User question: "Analyze a metric requiring a nonexistent column."
- Expected current plan: generated SQL fails or guard rejects; orchestrator catches and replans.
- SQL/tools used: SQL generation/execution, error handling, replan.
- Final answer behavior: bounded failure after threshold or refined plan.
- Failure mode: replan reason may be technical rather than analytical.
- Missing analytical behavior: schema-aware no-answer behavior and memory of rejected assumptions.

### B020: Multi-Step Investigation

- User question: "Find what changed in revenue by segment and product, then explain the biggest driver."
- Expected current plan: multiple SQL steps and final answer.
- SQL/tools used: segment query, product query, answer synthesis.
- Final answer behavior: can produce a useful answer if planned well.
- Failure mode: no enforced driver contribution model; may choose strongest-looking table.
- Missing analytical behavior: formal root-cause decomposition, hypothesis status, validation before recommendation.

## Baseline Findings

1. The runtime already supports bounded iteration, replanning, and trace persistence.
2. Reasoning-only steps exist, but the key analytical objects are still mostly string/list based.
3. SQL execution is still the dominant action type for most analysis.
4. Final answers can be grounded in observations, but evidence linkage is not strict enough.
5. Contradiction handling exists as a heuristic, not a full analytical policy.
6. Confidence is present, but not deeply calibrated.
7. There is no durable analytical memory for canonical metrics, joins, caveats, or validated findings.
8. Current behavior can handle useful SQL chains but does not yet guarantee analyst-grade investigation.

## Baseline Decision

This baseline is sufficient to proceed with `T002-T004` and Phase 1 contracts. It is not sufficient for release scoring. Live evals must be added before beta or production quality claims.


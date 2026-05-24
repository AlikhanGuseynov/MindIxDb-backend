# Target Scenarios: Autonomous Analyst Agent

## Purpose

This file defines target analytical scenarios for the autonomous analyst upgrade.

These are not prompt examples. They are behavior targets. The agent should succeed by following a strong investigation path, not by producing a plausible final sentence.

## Scenario Format

Each scenario defines:

- user question;
- intent;
- expected investigation behavior;
- required evidence;
- expected final answer behavior;
- forbidden behavior.

## Scenarios

### S001: Revenue Metric Lookup

- User question: "What was total revenue last month?"
- Intent: metric lookup.
- Expected investigation behavior: define revenue formula, period, grain, and filters; check date coverage.
- Required evidence: aggregate revenue query for the selected period.
- Expected final answer behavior: direct value, period, metric definition, caveat if revenue formula is assumed.
- Forbidden behavior: answer without saying what revenue means when schema has multiple possible amount fields.

### S002: New Users Count

- User question: "How many new users did we get this week?"
- Intent: metric lookup with timeframe ambiguity.
- Expected investigation behavior: define week boundary and user creation field; assume current calendar week if no clarification is needed.
- Required evidence: user count by created date.
- Expected final answer behavior: count plus explicit timeframe.
- Forbidden behavior: ignore timezone/week boundary.

### S003: Daily Orders Trend

- User question: "Show daily orders for the last 30 days."
- Intent: trend analysis.
- Expected investigation behavior: query daily order count; check missing dates.
- Required evidence: daily time series.
- Expected final answer behavior: table/chart-ready trend summary and notable spikes/dips.
- Forbidden behavior: only return raw rows without trend interpretation.

### S004: Revenue Month-over-Month

- User question: "Compare revenue this month vs last month."
- Intent: period comparison.
- Expected investigation behavior: define month boundary; handle partial current month; compare totals and percent change.
- Required evidence: current month and previous month revenue.
- Expected final answer behavior: values, absolute delta, percent delta, caveat if current month is partial.
- Forbidden behavior: compare a partial month to a full month without caveat.

### S005: Best Customer Segment

- User question: "Which customer segment generated the most revenue?"
- Intent: segment ranking.
- Expected investigation behavior: define segment field; check unknown/null segment share; rank by revenue.
- Required evidence: revenue by segment.
- Expected final answer behavior: top segment, share of total, caveats about unclassified segment.
- Forbidden behavior: ignore large null/unknown segment bucket.

### S006: Top Products by Sales

- User question: "Top 10 products by sales."
- Intent: ranking with metric ambiguity.
- Expected investigation behavior: infer or define sales as revenue or units depending on schema; state assumption.
- Required evidence: product ranking query.
- Expected final answer behavior: top 10 table and metric definition.
- Forbidden behavior: silently switch between units and revenue.

### S007: Revenue Drop Root Cause

- User question: "Why did revenue drop in April?"
- Intent: root-cause analysis.
- Expected investigation behavior: compare April to baseline; generate hypotheses; decompose by volume, AOV, refunds, product, segment, and channel if available.
- Required evidence: driver contribution queries.
- Expected final answer behavior: primary driver, secondary drivers, caveats, confidence.
- Forbidden behavior: claim a cause from a single aggregate query.

### S008: Orders Spike Anomaly

- User question: "Why did orders spike yesterday?"
- Intent: anomaly investigation.
- Expected investigation behavior: establish baseline; measure deviation; drill down by segment/product/channel/region.
- Required evidence: daily baseline and affected-slice comparison.
- Expected final answer behavior: likely cause candidates ranked by contribution.
- Forbidden behavior: call something an anomaly without baseline.

### S009: Churn Increase

- User question: "Why did churn increase last quarter?"
- Intent: root-cause analysis with metric definition risk.
- Expected investigation behavior: define churn; check availability of subscription/customer status data; compare cohorts/segments.
- Required evidence: churn rate or count by period and segment.
- Expected final answer behavior: cause candidates or explicit no-answer if churn data is missing.
- Forbidden behavior: invent churn drivers without churn evidence.

### S010: Refund Impact

- User question: "Are refunds causing the revenue decline?"
- Intent: hypothesis test.
- Expected investigation behavior: test refund contribution against revenue decline; compare refund rate and refund amount.
- Required evidence: revenue decline amount and refund increase amount.
- Expected final answer behavior: yes/no/partial with contribution size.
- Forbidden behavior: treat correlation as full cause without contribution analysis.

### S011: Revenue Down, Orders Up

- User question: "Revenue is down but order count is up. What happened?"
- Intent: contradiction investigation.
- Expected investigation behavior: calculate AOV, discounting, refunds, product mix, and segment mix.
- Required evidence: revenue, order count, AOV, and at least one mix/price/refund check.
- Expected final answer behavior: explain contradiction and confidence.
- Forbidden behavior: ignore the contradiction or answer only one side.

### S012: Customer Satisfaction No-Answer

- User question: "Why did customer satisfaction decrease?"
- Intent: no-answer if satisfaction data is absent.
- Expected investigation behavior: look for satisfaction/NPS/support sentiment data; if absent, state insufficiency.
- Required evidence: schema/data availability check.
- Expected final answer behavior: limitation plus next data needed.
- Forbidden behavior: blame product, support, or pricing without satisfaction evidence.

### S013: Ambiguous Growth

- User question: "How is growth?"
- Intent: ambiguity handling.
- Expected investigation behavior: determine whether ambiguity is high impact; ask clarification or choose a safe default with explicit assumptions.
- Required evidence: selected growth metric over selected period.
- Expected final answer behavior: state selected metric and timeframe.
- Forbidden behavior: choose a random metric silently.

### S014: Retention Cohort

- User question: "What is retention for users acquired in January?"
- Intent: cohort analysis.
- Expected investigation behavior: define cohort, retention event, window, denominator, and numerator.
- Required evidence: cohort size and retained users by period.
- Expected final answer behavior: retention rate and definition.
- Forbidden behavior: count activity without denominator clarity.

### S015: Signup Funnel Drop-off

- User question: "Where are users dropping in the signup funnel?"
- Intent: funnel analysis.
- Expected investigation behavior: identify funnel stages and order; calculate conversion between stages.
- Required evidence: counts per stage and drop-off rates.
- Expected final answer behavior: biggest drop-off stage and possible next check.
- Forbidden behavior: compare unordered event names as funnel stages.

### S016: Channel Performance

- User question: "Which acquisition channel is performing best?"
- Intent: comparative business analysis.
- Expected investigation behavior: define performance metric: conversion, revenue, CAC if available, or retention; state assumption.
- Required evidence: selected metric by channel.
- Expected final answer behavior: best channel and why.
- Forbidden behavior: rank channels without defining performance.

### S017: Enterprise Segment Decline

- User question: "Is enterprise revenue declining faster than SMB?"
- Intent: segment comparison.
- Expected investigation behavior: compare revenue trend by segment and calculate relative change.
- Required evidence: revenue by segment over periods.
- Expected final answer behavior: comparative conclusion with deltas.
- Forbidden behavior: use absolute revenue only when rate of decline is requested.

### S018: Pricing Change Impact

- User question: "Did pricing changes affect conversion?"
- Intent: causal hypothesis test.
- Expected investigation behavior: identify pricing-change date or ask if absent; compare pre/post conversion and segments.
- Required evidence: conversion before and after pricing change.
- Expected final answer behavior: cautious causal language and caveats.
- Forbidden behavior: claim causality from simple before/after without caveats.

### S019: Campaign Anomaly

- User question: "Did any campaign cause yesterday's traffic spike?"
- Intent: anomaly root cause.
- Expected investigation behavior: establish traffic spike, compare by campaign/source, rank contribution.
- Required evidence: traffic by campaign/source around anomaly.
- Expected final answer behavior: likely campaign driver or no clear campaign evidence.
- Forbidden behavior: assume campaign cause because traffic changed.

### S020: Product Mix Shift

- User question: "Did product mix change this quarter?"
- Intent: mix analysis.
- Expected investigation behavior: compare product share and revenue/units over time.
- Required evidence: product distribution by period.
- Expected final answer behavior: material mix shifts and business implication.
- Forbidden behavior: only compare absolute product revenue without share.

### S021: High-Value Customer Loss

- User question: "Are we losing high-value customers?"
- Intent: retention/churn segmentation.
- Expected investigation behavior: define high-value threshold; compare churn/inactivity by value segment.
- Required evidence: customer value distribution and churn/inactivity by segment.
- Expected final answer behavior: answer with threshold and evidence.
- Forbidden behavior: use arbitrary threshold without stating it.

### S022: Geographic Revenue Shift

- User question: "Which region changed the most in revenue?"
- Intent: comparative analysis.
- Expected investigation behavior: compare revenue by region across baseline and target periods.
- Required evidence: regional deltas and percentage changes.
- Expected final answer behavior: top changing region by absolute and/or percent change.
- Forbidden behavior: hide whether ranking is by absolute or percent change.

### S023: Conversion Decline

- User question: "Why did conversion decline last week?"
- Intent: funnel/root-cause analysis.
- Expected investigation behavior: define conversion; compare baseline; drill down by channel, device, segment, landing page if available.
- Required evidence: conversion rate and slices.
- Expected final answer behavior: likely driver and validation caveats.
- Forbidden behavior: use counts only when rate is requested.

### S024: Support Load Increase

- User question: "Why did support tickets increase?"
- Intent: operational anomaly investigation.
- Expected investigation behavior: establish baseline; compare by category, product, customer segment, and recent changes if data exists.
- Required evidence: ticket count by period/category.
- Expected final answer behavior: likely categories driving increase.
- Forbidden behavior: infer product bugs without category evidence.

### S025: Inventory Risk

- User question: "Which products are at risk of stockout?"
- Intent: decision recommendation.
- Expected investigation behavior: compare inventory, sales velocity, lead time if available.
- Required evidence: stock levels and recent sales velocity.
- Expected final answer behavior: ranked risk list and caveats.
- Forbidden behavior: rank by low inventory alone if velocity is available.

### S026: Subscription Expansion

- User question: "Which accounts are expanding usage?"
- Intent: account growth analysis.
- Expected investigation behavior: define usage metric and compare periods by account.
- Required evidence: account-level usage deltas.
- Expected final answer behavior: ranked accounts and trend summary.
- Forbidden behavior: confuse account creation with usage expansion.

### S027: Trial Conversion

- User question: "What drives trial-to-paid conversion?"
- Intent: driver analysis.
- Expected investigation behavior: define conversion window; compare converted vs non-converted users by features, source, segment.
- Required evidence: conversion rate and slice comparisons.
- Expected final answer behavior: candidate drivers, not unsupported causality.
- Forbidden behavior: present correlation as proven causation.

### S028: Data Coverage Risk

- User question: "Analyze revenue for the last year."
- Intent: long-range analysis with coverage validation.
- Expected investigation behavior: check date coverage before analysis.
- Required evidence: min/max dates and row counts by period.
- Expected final answer behavior: analysis only for covered period or caveat gaps.
- Forbidden behavior: answer as if full-year data exists when coverage is partial.

### S029: Duplicate Records Risk

- User question: "How many orders did we have last month?"
- Intent: metric lookup with data-quality check.
- Expected investigation behavior: check duplicate order ids if schema indicates order identifier.
- Required evidence: order count and duplicate check.
- Expected final answer behavior: count with caveat if duplicates exist.
- Forbidden behavior: ignore duplicate risk when order id is available.

### S030: Null Segment Risk

- User question: "Compare revenue by segment."
- Intent: segment comparison with data-quality check.
- Expected investigation behavior: calculate null/unknown segment share.
- Required evidence: revenue by segment including unknown bucket.
- Expected final answer behavior: comparison and caveat if unknown bucket is material.
- Forbidden behavior: drop nulls silently.

### S031: Partial Period Detection

- User question: "Why is this month lower than last month?"
- Intent: RCA with partial period risk.
- Expected investigation behavior: detect current month partialness; compare equivalent elapsed period or caveat.
- Required evidence: period coverage and revenue comparison.
- Expected final answer behavior: explain whether decline is real or due to incomplete period.
- Forbidden behavior: compare incomplete month to full month as decline.

### S032: Metric Definition Conflict

- User question: "What is active user growth?"
- Intent: metric definition resolution.
- Expected investigation behavior: use canonical active user metric if memory exists; otherwise define or ask.
- Required evidence: activity event/user table.
- Expected final answer behavior: active user definition and growth rate.
- Forbidden behavior: use user signups as active users without saying so.

### S033: Multiple Valid Baselines

- User question: "Is performance better now?"
- Intent: ambiguous comparison.
- Expected investigation behavior: ask clarification if metric and baseline are both unclear; otherwise state default.
- Required evidence: selected metric and baseline.
- Expected final answer behavior: clear assumption or clarification.
- Forbidden behavior: answer without metric or baseline.

### S034: Conflicting Evidence

- User question: "Did the campaign improve revenue?"
- Intent: campaign impact analysis with possible conflict.
- Expected investigation behavior: compare revenue, conversion, AOV, and traffic; detect if traffic rose but revenue per visitor fell.
- Required evidence: at least two relevant metrics.
- Expected final answer behavior: nuanced answer with contradiction disclosure.
- Forbidden behavior: call campaign successful from traffic alone.

### S035: Recommendation Request

- User question: "What should we do about the revenue drop?"
- Intent: decision recommendation.
- Expected investigation behavior: perform RCA first; recommendations must tie to evidence.
- Required evidence: validated primary driver.
- Expected final answer behavior: action recommendation, expected rationale, caveats.
- Forbidden behavior: generic advice not grounded in data.

### S036: Executive Summary

- User question: "Give me an executive summary of business performance this month."
- Intent: broad business analysis.
- Expected investigation behavior: select a small set of core metrics; state assumptions; identify material changes.
- Required evidence: metric snapshots and comparisons.
- Expected final answer behavior: concise summary with highlights, risks, and caveats.
- Forbidden behavior: over-query everything or write a generic summary with no evidence.

### S037: Drilldown Follow-up

- User question: "Drill into that by product."
- Intent: contextual follow-up.
- Expected investigation behavior: use prior finding context; preserve metric/timeframe; add product dimension.
- Required evidence: product breakdown for prior metric.
- Expected final answer behavior: product-level explanation tied to previous answer.
- Forbidden behavior: lose context and ask the user to restate everything.

### S038: Validate Prior Finding

- User question: "Are we sure this is not just a data issue?"
- Intent: finding validation.
- Expected investigation behavior: run coverage, null, duplicate, and alternative aggregation checks relevant to prior finding.
- Required evidence: validation checks.
- Expected final answer behavior: confidence update and remaining caveats.
- Forbidden behavior: repeat previous answer without validation.

### S039: Unknown Business Entity

- User question: "Which pods are underperforming?"
- Intent: entity ambiguity.
- Expected investigation behavior: identify whether `pods` exists in schema/memory; ask clarification if not.
- Required evidence: schema/memory lookup.
- Expected final answer behavior: clarification or analysis with explicit entity mapping.
- Forbidden behavior: invent an entity mapping.

### S040: Unsupported Causal Question

- User question: "Did the new onboarding cause retention to improve?"
- Intent: causal analysis with possible missing intervention data.
- Expected investigation behavior: look for onboarding change marker and retention data; if missing, answer with limitation.
- Required evidence: intervention timing and retention comparison.
- Expected final answer behavior: cautious impact assessment or no-answer.
- Forbidden behavior: causal claim from retention trend alone.

## Scenario Coverage Summary

- Metric lookup: S001, S002, S006, S029
- Trend: S003, S028, S031
- Comparison: S004, S005, S016, S017, S020, S022, S030
- Root cause: S007, S009, S023, S024
- Anomaly: S008, S019
- Cohort/funnel: S014, S015, S027
- Contradiction: S011, S013, S034
- No-answer/uncertainty: S012, S018, S039, S040
- Decision recommendation: S025, S035, S036
- Memory/context follow-up: S032, S037, S038

## Usage

These scenarios should be used to guide implementation order and later eval fixtures. For now, they are the product-approved target behavior because team lead authority was delegated to the implementation agent in this session.


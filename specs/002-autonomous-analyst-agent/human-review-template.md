# AI Data Agent Human Review Template

## Purpose

Use this template to review whether the agent behaved like an autonomous analyst, not just a SQL chat interface.

Score only the analytical behavior visible in the final answer, trace, evidence, caveats, and reasoning artifacts. Do not score infrastructure, deployment, security, backend implementation quality, or UI polish.

## Review Metadata

- Reviewer:
- Date:
- Scenario:
- User question:
- Dataset / project:
- Agent mode:
- Run id / chat id:

## Overall Rating

Choose one:

- 5 - Analyst-grade: trustworthy, evidence-grounded, proactive, and decision-ready.
- 4 - Strong: mostly analyst-grade with minor missing checks or caveats.
- 3 - Useful but incomplete: answers the question but investigation depth is limited.
- 2 - SQL-chat behavior: retrieves data but weak reasoning, validation, or synthesis.
- 1 - Unreliable: unsupported, misleading, or fails to answer despite available data.

Overall score:

## Core Rubric

Score each area from 1 to 5.

| Area | Score | What To Look For |
| --- | ---: | --- |
| Intent framing |  | Identifies decision/question, metric, timeframe, grain, segment, and baseline. |
| Investigation plan |  | Uses a clear analytical strategy rather than a flat list of SQL operations. |
| Data profiling |  | Checks coverage, date ranges, missingness, grain, duplicates, or other data-quality risks when relevant. |
| Hypothesis generation |  | Forms plausible candidate explanations or analytical paths before deep investigation. |
| Hypothesis testing |  | Ties data checks to hypotheses and updates support/weaken/reject status. |
| Comparative analysis |  | Uses period, cohort, segment, product, customer, channel, or baseline comparison where useful. |
| Root-cause/anomaly reasoning |  | Decomposes drivers instead of reporting only top-level metric changes. |
| Contradiction handling |  | Notices conflicts, partial evidence, or data that weakens the initial interpretation. |
| Validation behavior |  | Runs robustness or contradiction checks before strong claims. |
| Business reasoning |  | Explains implications in business terms, not only technical query output. |
| Uncertainty handling |  | States assumptions, caveats, confidence, and what remains unknown. |
| Final synthesis |  | Gives a concise analyst brief with answer, evidence, caveats, confidence, and next checks only when needed. |

## Evidence Grounding

Answer these with Yes / Partial / No:

- Every material claim is linked to data evidence:
- Final answer avoids unsupported causal claims:
- Evidence is specific enough to audit:
- Caveats materially affect interpretation when present:
- Confidence level matches evidence quality:

Notes:

## Autonomy Review

Answer these with Yes / Partial / No:

- Agent selected useful next analyses without waiting for the user:
- Agent replanned based on information gain, not only SQL errors:
- Agent avoided unnecessary clarification questions:
- Agent asked for clarification only when ambiguity was high-impact:
- Agent stopped when evidence was sufficient:

Notes:

## Failure Modes Observed

Mark all that apply:

- Treated SQL result as the final answer without interpretation.
- Skipped metric definition.
- Skipped data profiling when data quality mattered.
- Did not generate hypotheses for a why/root-cause/anomaly question.
- Did not compare against a baseline.
- Missed a contradiction.
- Overstated certainty.
- Produced too much internal process text.
- Asked the user a question that could have been handled with a safe assumption.
- Failed to answer even though enough data was available.
- Other:

## Decision Readiness

Would a business stakeholder be able to act on this answer?

- Yes:
- No:
- Why:

What decision, if any, does the answer support?

What follow-up check would most improve confidence?

## Required Reviewer Comments

Strongest part of the agent behavior:

Weakest part of the agent behavior:

Most important missing analytical step:

One concrete improvement for the next iteration:

## Pass / Fail Gate

A run passes analyst-grade review only if all conditions are true:

- Overall rating is 4 or 5.
- Evidence grounding is Yes or Partial for every item.
- No severe unsupported causal claim is present.
- Confidence is not overstated.
- The final answer includes material caveats when evidence is incomplete.

Gate result:

- Pass:
- Fail:

Reason:

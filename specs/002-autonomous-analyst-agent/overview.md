# AI Data Agent Autonomous Analyst Upgrade

## Purpose

This specification describes how to move MindIxDb AI Data Agent from a reactive SQL assistant to a top-tier autonomous analyst.

The goal is not to make the agent produce longer answers. The goal is to make the agent conduct real analytical investigations:

- frame the business question;
- define metrics and assumptions;
- profile available data before trusting it;
- generate and test hypotheses;
- compare periods, cohorts, segments, products, and channels;
- detect contradictions and weak evidence;
- replan based on information gain;
- communicate uncertainty clearly;
- produce a concise analyst-grade conclusion.

## Current Baseline

The backend already has a first agent runtime under `AgentRuntime:UseAgent=true`.

Relevant files:

- `MindIxDb/src/Application/Services/AgentOrchestrator.cs`
- `MindIxDb/src/Application/Services/AgentPlanner.cs`
- `MindIxDb/src/Application/Services/AgentObserver.cs`
- `MindIxDb/src/Application/Services/AgentTraceWriter.cs`
- `MindIxDb/src/Application/Orchestration/AgentExecutionModels.cs`
- `MindIxDb/src/Application/Services/PromptBuilder.cs`
- `MindIxDb/src/Application/DTOs/Agent/AgentRuntimeOptions.cs`

This baseline is useful, but it is not yet a production-grade autonomous analyst. It has early analytical primitives, but they are not complete enough to deliver stable top-tier behavior across real business cases.

## Why This Is Needed

The current risk is that the system can look intelligent while still acting mostly as a SQL executor:

- it may run useful queries without having a strong investigation strategy;
- it may answer without testing competing explanations;
- it may not know when a finding is weak or contradicted;
- it may not preserve business context as analytical memory;
- it may not measure whether the reasoning path was actually good.

For leadership, the business value of this upgrade is a more autonomous data analyst:

- fewer manual follow-up questions from users;
- faster root-cause and anomaly investigation;
- more reliable decision support;
- reusable analytical memory across conversations;
- measurable quality through evals and review rubrics.

For engineering, the value is a controlled architecture:

- explicit runtime contracts instead of prompt-only behavior;
- task-specific workflows for RCA, anomaly, comparison, and validation;
- evidence-linked outputs;
- regression tests and evaluation metrics;
- staged release gates.

## Target Outcome

After this roadmap is implemented, a user should be able to ask:

> Why did revenue drop last month?

The agent should not immediately produce a single SQL query and final text. It should:

1. identify the target metric, timeframe, comparison baseline, and assumptions;
2. profile the data needed to trust the analysis;
3. form hypotheses such as volume drop, AOV drop, refund increase, customer segment decline, channel mix shift, or data coverage issue;
4. test those hypotheses with data;
5. compare drivers by contribution;
6. check for contradictions;
7. stop only when evidence is sufficient or limitations are explicit;
8. answer with a brief, evidence, caveats, confidence, and next recommended checks.

## Non-Goals

This roadmap does not focus on:

- infrastructure redesign;
- deployment strategy;
- security hardening;
- generic backend refactoring;
- observability as a standalone platform concern;
- visual redesign unrelated to analytical trace and evidence presentation.

Those areas can be addressed separately. This spec is only about analytical intelligence and agent behavior.

## Success Definition

The upgrade is successful when the agent consistently behaves like an analyst rather than a chat interface to SQL:

- it can decompose ambiguous business questions;
- it can run multi-step investigations without the user manually driving every query;
- it can explain why each check was performed;
- it can reject weak conclusions;
- it can surface uncertainty without hiding behind generic disclaimers;
- it can produce useful recommendations grounded in evidence.


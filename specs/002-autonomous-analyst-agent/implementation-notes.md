# Implementation Notes

## Important Constraint

Do not treat this as prompt tuning. Prompt changes are only useful after runtime contracts, validation, and evals exist.

The strongest implementation risk is creating answers that sound more analytical without becoming more reliable. Every new behavior must be testable through evidence, confidence, contradiction handling, or eval results.

## Current Code Already Has Early Primitives

The current runtime already includes some fields and behavior that point in the right direction:

- `AgentExecutionPlan.InvestigationGoal`
- `AgentExecutionPlan.BusinessQuestion`
- `AgentExecutionPlan.MetricDefinition`
- `AgentStepObservation.Hypothesis`
- `AgentStepObservation.Evidence`
- `AgentStepObservation.Contradictions`
- `AgentStepObservation.InformationGain`
- `AgentInvestigationState`
- `AgentObserver` checks for contradiction risk and confidence
- `AgentPlanner.MapToolKind` recognizes analytical step types

These should be considered a starting point, not the finished architecture.

## Main Gap

The current primitives are mostly string/list based and prompt-dependent. They need to become enforceable runtime contracts.

Examples:

- A hypothesis should have id, statement, status, confidence, supporting evidence, weakening evidence, and tested-at timestamps.
- Evidence should know which query/tool produced it and which hypothesis it supports or weakens.
- A finding should not become high confidence unless validation checks have passed.
- A contradiction should force replan or explicit caveat before synthesis.

## Recommended Development Strategy

1. Add contracts and tests first.
2. Upgrade planner output validation before adding more step types.
3. Implement reasoning-only steps without SQL.
4. Implement SQL-backed workflows one by one.
5. Upgrade observer decisions.
6. Add evals and run them continuously.
7. Add memory only after validated findings exist.
8. Add frontend trace/evidence UI after backend metadata stabilizes.

## Suggested New Files

Backend:

- `MindIxDb/src/Application/Orchestration/AgentAnalyticalModels.cs`
- `MindIxDb/src/Application/Services/AnalyticalMemoryService.cs`
- `MindIxDb/src/Application/Interfaces/IAnalyticalMemoryService.cs`
- `MindIxDb/src/Domain/Entities/AnalyticalMemoryItem.cs`
- `MindIxDb.Tests/AgentAnalyticalModelTests.cs`
- `MindIxDb.Tests/AnalyticalMemoryServiceTests.cs`
- `MindIxDb.Tests/Evals/AgentEvalRunnerTests.cs`

Frontend:

- Update existing chat message rendering files rather than creating a separate page first.
- Start with optional metadata rendering in `MindIxDb-front/src/app/features/chat/chat/chat.component.*`.

## Suggested Refactors

Keep refactors narrow:

- split large orchestration behavior into private methods first;
- extract services only when behavior becomes independently testable;
- do not redesign message persistence unless current trace artifacts become insufficient;
- do not change public API contracts unless optional metadata is not enough.

## Engineering Acceptance Standard

A task is not done when the code compiles. A task is done when:

- behavior is represented in structured state;
- state is persisted or traceable if user-visible;
- unit tests cover deterministic logic;
- integration or eval tests cover agent behavior;
- failure modes are explicit;
- final answer quality improves on at least one golden scenario without regressing others.


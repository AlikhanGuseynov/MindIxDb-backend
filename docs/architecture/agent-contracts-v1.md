# Agent Contracts v1

## Purpose
These contracts capture agent-level intent, planning, and completion state without changing the existing chat pipeline. They are JSON-friendly models intended for future storage in `Message.AiAnswer` or `MessageStep.OutputJson`.

## Model Overview
- **Goal**: concise, 1–2 sentence objective.
- **DoneCriteria**: 3–6 verifiable criteria.
- **Plan**: ordered list of `PlanStep` entries (mutable).
- **PlanHistory**: list of plan change operations (`PlanOp`) rather than snapshots.
- **ControllerDecision**: high-level control signal and reason.
- **FinalCheck**: completion status with completed vs. incomplete criteria.

## JSON Example
A compact payload that includes plan, history, and final check:

```json
{
  "goal": {
    "text": "Explain the top 3 revenue drivers for Q1 and summarize the findings."
  },
  "doneCriteria": {
    "items": [
      "Identify the top 3 revenue drivers for Q1",
      "Provide a short summary of key contributors",
      "Clarify any data limitations in one sentence"
    ]
  },
  "plan": {
    "steps": [
      {
        "stepId": "s1",
        "type": "ExecuteSql",
        "title": "Fetch Q1 revenue drivers",
        "intent": "Get aggregated revenue by driver",
        "expectedOutput": "table",
        "status": "pending"
      },
      {
        "stepId": "s2",
        "type": "Summarize",
        "title": "Summarize results",
        "intent": "Explain the main revenue contributors",
        "expectedOutput": "text",
        "status": "pending",
        "dependsOn": ["s1"]
      }
    ]
  },
  "planHistory": {
    "ops": [
      {
        "opId": "op-1",
        "type": "addStep",
        "stepId": "s1",
        "reason": "Need data for ranking",
        "timestampUtc": "2024-06-01T10:00:00Z"
      }
    ]
  },
  "finalCheck": {
    "status": "partial",
    "completedCriteria": [
      "Identify the top 3 revenue drivers for Q1"
    ],
    "incompleteCriteria": [
      "Provide a short summary of key contributors",
      "Clarify any data limitations in one sentence"
    ]
  }
}
```

## Validation Rules (Summary)
- **Goal**: 1–2 sentences, no `SELECT`, no “step/steps”, no enumerations.
- **DoneCriteria**: 3–6 non-empty items, each ≤ 140 characters.
- **PlanStep**: must include `stepId`, `type`, `title`, `intent`, `status`, `expectedOutput`.
- **Warning**: if `expectedOutput` is `detail` and `dataVolume` is `large`, validation returns a warning note.

## Status
This document describes **v1** and remains valid for the original agent contracts.

## Deprecated / superseded by v2
StepResult v2 (LLM-safe payload + large-data policy) is documented in
[agent-contracts-v2.md](agent-contracts-v2.md). v1 is still valid but does not include StepResult v2.

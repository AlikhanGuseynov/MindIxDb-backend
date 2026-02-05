# Agent Contracts v3 (Controller v1)

## Purpose
v3 introduces a rule-based Controller layer that evaluates StepResult v2 after each step and decides whether to continue, stop, ask the user, or mark a replanning need — without calling an LLM and without changing UI/SignalR payloads.

## Flow Overview
**Goal → Plan → Step → StepResult v2 → ControllerDecision**

1. Goal and DoneCriteria define intent and completion conditions.
2. Plan defines ordered steps (no replanning performed yet).
3. Each step produces StepResult v2 (LLM-safe).
4. Controller v1 evaluates the last StepResult v2 and returns a ControllerDecision.
5. Chat pipeline reacts (continue/stop/ask user/replan marker) without changing UI payloads.

## Controller Contracts
### ControllerInput
```json
{
  "goal": { "text": "..." },
  "doneCriteria": { "items": ["..."] },
  "plan": { "steps": [] },
  "lastStepResult": { "rowCount": 10, "schema": [] },
  "recentFindings": ["optional short bullets"]
}
```

### ControllerDecision
```json
{
  "decision": "CONTINUE | REPLAN | ASK_USER | STOP",
  "reason": "string",
  "triggerStepId": "s2",
  "notes": ["optional"]
}
```

## Rule-Based Decision Table (v1)
Order is strict:

1) **ASK_USER**
- `qualityFlags` contains `ambiguous`
- Missing evidence to evaluate DoneCriteria
- Schema lacks key columns required by Goal

2) **REPLAN**
- `qualityFlags` contains `weakSignal`
- `dataVolume = large` and `summaryTables` missing
- Strong signal detected (needs drill-down)

3) **STOP**
- All DoneCriteria completed
- No remaining plan value
- `qualityFlags` contains `error` and recovery not possible

4) **CONTINUE**
- Default if none of the above matched

## ChatMessageProcessor Integration
- After each step finishes and StepResult v2 is created, the Controller decides.
- Decision is stored in `Message.AiAnswer` as a JSON envelope (plan + controller decisions).
- **CONTINUE:** proceed with next step.
- **STOP:** stop executing further steps and finalize.
- **ASK_USER:** stop and emit a single `Text` MessagePart with a clarification request.
- **REPLAN:** stop execution; decision is recorded (no replanning executed).

## What v3 Adds Over v2
| Feature | v2 | v3 |
| --- | --- | --- |
| LLM-safe StepResult v2 | ✅ | ✅ |
| Large data policy | ✅ | ✅ |
| Controller decision layer | ❌ | ✅ |
| Rule-based agent loop | ❌ | ✅ |

## Versioning & Compatibility
- **v1:** intent + plan contracts.
- **v2:** StepResult v2 (LLM-safe + large-data policy).
- **v3:** Controller decision layer.

**Compatibility:**
- v1 and v2 remain valid, but incomplete on their own.
- v3 is the current version and adds decision-making without changing UI/SignalR payloads.

## Status
v3 is **current**. v1 and v2 are still valid but incomplete in isolation.

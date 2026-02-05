# Agent Contracts v8 (Controller v2 runtime integration)

## Overview
Version v8 adds **runtime configuration and guardrails** for LLM-based Controller v2. It does not change agent contracts. Instead, it allows Controller v2 to be enabled/disabled through config, enforces hard timeouts/retries/prompt limits, and guarantees safe fallback to Controller v1.

## What v8 adds vs v7
- **Configuration control** for Controller v2 (`Chat:ControllerMode`).
- **Auto-mode with fallback** on LLM failures or validation errors.
- **Runtime guards**: timeout, retry limits, and prompt size limits.

## ControllerMode
`Chat:ControllerMode` supports:
- `v1` — always use Controller v1 (rule-based, deterministic).
- `v2` — always use Controller v2 (with fallback on errors).
- `auto` — prefer Controller v2 but fall back to v1 on timeout/validation errors.

**Recommendations:**
- **Production:** start with `v1`, then move to `auto` after validation.
- **Staging:** `auto` to test LLM decisions with fallback safety.
- **Experiments:** `v2` when actively validating LLM behavior.

## Runtime guards
- **Timeout:** `Chat:ControllerTimeoutMs` (default 2500ms).
- **Retries:** `Chat:ControllerMaxRetries` (default 1). Retries happen only on network errors/timeouts.
- **Prompt size:** `Chat:ControllerMaxPromptTokens` (default 800). The prompt builder trims preview rows to fit. If still too large, it raises a controlled exception and falls back to v1.

## Fallback guarantees
Fallback to Controller v1 happens when:
- LLM call fails or times out.
- Response validation fails (invalid JSON, schema violations, forbidden tokens).
- Prompt size exceeds limits after trimming.

**Why stability is preserved:**
- v1 remains deterministic and always available.
- v2 is a best-effort enhancement; errors do not propagate to users.

## Prompt size & safety limits
Limits protect latency and prevent oversized prompts:
- Trims `previewRows` first.
- Keeps only the last 3 PlanHistory ops.
- If still too large → controlled exception → fallback.

## Example configuration
```json
{
  "Chat": {
    "ControllerMode": "auto",
    "ControllerTimeoutMs": 2500,
    "ControllerMaxRetries": 1,
    "ControllerMaxPromptTokens": 800
  }
}
```

## End-to-end flow (v8)
Goal → Plan → Step → StepResult v2
→ Controller (v2 | fallback v1)
→ REPLAN / ASK_USER / STOP
→ FinalCheck

## Versioning & compatibility
- **v8 is the current stable version** (adds config-driven Controller v2 integration).
- v1–v7 remain valid but do not include runtime integration controls.


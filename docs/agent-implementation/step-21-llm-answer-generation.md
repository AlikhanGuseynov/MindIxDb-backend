# Step 21 — LLM Final Answer Generation with Deterministic Fallback

## Why this change
The ChatAgent runtime previously always relied on deterministic templated answer text in `AgentResponseBuilder`. That made responses fast and predictable, but repetitive for end users.

This step keeps deterministic behavior as a safe fallback while adding an LLM-first answer generation pass for richer final responses.

## What changed

### 1) New abstraction
- Added `IAgentAnswerGenerator`:
  - `Task<string> GenerateAnswerAsync(AgentExecutionContext context, CancellationToken cancellationToken)`

### 2) New prompt builder
- Added `AgentAnswerPromptBuilder` to build compact final-answer prompts that include:
  - user question
  - detected intent
  - executed SQL
  - relevant tables
  - safe result preview
  - row/truncation metadata
- Prompt is intentionally short and preview-limited.

### 3) New LLM generator
- Added `LlmAgentAnswerGenerator`:
  - uses existing AI provider infrastructure (`IAiProviderFactory`)
  - currently calls `AiModel.Gpt41Mini` like other ChatAgent LLM usage
  - emits observability traces for start/success/failure

### 4) SummarizeResultTool behavior update
`SummarizeResultTool` now:
1. Builds deterministic response payload via `AgentResponseBuilder` (always available)
2. Reads `AgentRuntime:UseLlmAnswerGeneration`
3. If enabled, attempts LLM answer generation
4. If successful, overrides `response.FinalAnswer` and sets `response.ResponseMode = "llm-context-success"`
5. If LLM fails, keeps deterministic answer and marks fallback mode (`deterministic-context-fallback`)

This preserves the existing runtime pipeline and contracts while improving final answer quality.

## Configuration
Added runtime flag:

```json
"AgentRuntime": {
  "UseLlmAnswerGeneration": true
}
```

- `true` (default): LLM-first final answer generation, deterministic fallback on failure
- `false`: deterministic-only final answer generation

## Observability
`IAgentObservabilityService` now tracks:
- `llm_answer_generation_started`
- `llm_answer_generation_success`
- `llm_answer_generation_failed`

Recorded metadata/tags include:
- prompt token estimate
- duration milliseconds
- fallback usage
- error message (for failures)

## Safety guardrails for LLM prompt payload
Before sending result data to the LLM prompt:
- preview rows are capped
- preview columns are capped
- large cell values are truncated
- large payloads are truncated
- binary-like payloads are replaced with a safe marker

These limits reduce token usage and avoid large/raw payload leakage while still providing enough context for a useful explanation.

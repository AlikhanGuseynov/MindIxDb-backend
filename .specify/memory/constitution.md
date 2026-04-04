<!--
Sync Impact Report
Version change: template -> 1.0.0
Modified principles:
- Template Principle 1 -> I. Clean Architecture Boundaries
- Template Principle 2 -> II. Security, Tenant Isolation, and Secret Handling
- Template Principle 3 -> III. Safe SQL Execution
- Template Principle 4 -> IV. Deterministic AI and Agent Orchestration
- Template Principle 5 -> V. Explicit Design, Observability, and Extensibility
Added sections:
- Backend Delivery Standards
- Verification and Review Workflow
Removed sections:
- None
Templates requiring updates:
- ✅ .specify/templates/plan-template.md
- ✅ .specify/templates/spec-template.md
- ✅ .specify/templates/tasks-template.md
- ✅ .specify/templates/agent-file-template.md
- ⚠ pending: .specify/templates/commands/*.md (directory not present in this repository)
Follow-up TODOs:
- None
-->
# MindIxDb Backend Constitution

## Core Principles

### I. Clean Architecture Boundaries
MindIxDb Backend MUST preserve strict Clean Architecture boundaries. Domain code MUST remain
pure, framework-independent, and free of persistence, transport, or infrastructure concerns.
Application code MUST own use cases, orchestration, validation, and business rules.
Infrastructure MUST contain only external integrations and technical implementations. The Api
layer MUST stay thin and delegate behavior to Application services. Business logic MUST NOT live
in controllers, middleware, EF models, or transport adapters. All dependencies MUST point
inward toward Application and Domain because boundary drift makes the system harder to secure,
test, and extend safely.

### II. Security, Tenant Isolation, and Secret Handling
Every operation MUST be scoped to the current user, organization, and project. Access checks are
mandatory before any chat, script, database, query, export, or agent action. Cross-project and
cross-organization access MUST be denied by default when scope is missing, ambiguous, or cannot
be proven. Database credentials, API keys, and equivalent secrets MUST NOT be stored or exposed
in plain form in domain data, logs, DTOs, or message payloads. Secret material MUST be resolved
through secure configuration or secret providers whenever available because tenant isolation and
credential hygiene are core platform guarantees.

### III. Safe SQL Execution
Read-only SQL execution is the default and required posture. The system MUST reject INSERT,
UPDATE, DELETE, ALTER, DROP, TRUNCATE, EXEC, MERGE, COPY, multi-statement execution, and any
other mutating or dangerous SQL unless a separately governed mechanism explicitly allows it.
Generated SQL MUST pass validation before execution, MUST be database-engine aware, and MUST
apply limits, pagination, timeouts, or equivalent guardrails to prevent runaway queries. Raw LLM
output MUST NEVER be executed directly because model output is untrusted and database safety is a
non-negotiable backend responsibility.

### IV. Deterministic AI and Agent Orchestration
AI output MUST be treated as untrusted input at every boundary. Plans returned by LLMs MUST be
parsed, validated, constrained to explicitly allowed actions, and rejected on schema or policy
violations. Agent execution MUST be step-based, explicit, observable, and fail in a controlled
way with clear status, result, and error states per step. The backend MUST provide deterministic
fallback behavior when planning or execution fails. Predictable orchestration MUST be preferred
over opaque autonomous behavior so failures remain explainable and recoverable.

### V. Explicit Design, Observability, and Extensibility
Backend code MUST favor explicit interfaces, focused methods, DTO-based API contracts, unified
error handling, and naming conventions that make intent obvious, including `ReqDto` and `ResDto`
suffixes where applicable. Repositories MUST encapsulate persistence concerns, async I/O MUST be
used consistently, and query logic MUST stay readable and optimized rather than hidden behind
generic indirection. Important actions including access decisions, agent steps, generated SQL,
and execution failures MUST be observable through structured logs and traceable flow metadata
without leaking secrets. New database engines, agent tools, exporters, and integrations MUST be
added behind clear contracts instead of rewriting core orchestration. Every abstraction MUST
justify its existence because maintainability is more valuable than cleverness.

## Backend Delivery Standards

- Api contracts MUST use DTOs and MUST NOT expose domain entities directly.
- Validation MUST happen at input boundaries and again before dangerous operations such as SQL
  execution, access grants, or external side effects.
- Persistence changes MUST evolve safely through explicit migrations, stable internal identifiers,
  and careful avoidance of N+1 queries or uncontrolled eager loading.
- Public identifiers MAY be encoded for transport, but authorization and internal logic MUST rely
  on stable native identifiers and proven tenant scope.
- Background jobs, SignalR flows, and integration handlers MUST follow the same security,
  observability, and exception handling rules as HTTP endpoints.

## Verification and Review Workflow

- Business rules MUST be covered by unit tests.
- Critical workflows MUST have integration coverage, especially access control, SQL validation,
  agent planning, orchestration steps, and query execution paths.
- Bug fixes SHOULD include regression coverage whenever practical; omissions MUST be justified in
  the change record or review discussion.
- Feature plans and tasks MUST include constitution checks for architecture boundaries, tenant
  isolation, SQL safety, observability, and required tests before implementation begins.
- Reviews MUST reject changes that introduce hidden behavior, cross-layer leakage, unsafe SQL
  paths, missing authorization checks, or unobservable agent behavior.

## Governance

This constitution is the authoritative backend engineering policy for MindIxDb Backend and
supersedes conflicting local habits or undocumented conventions. Amendments MUST be made through
reviewed repository changes that update this document and any affected templates or guidance files
in the same change set. Versioning follows semantic versioning for governance: MAJOR for
backward-incompatible principle changes or removals, MINOR for new principles or materially
expanded obligations, and PATCH for clarifications that do not alter expected behavior. Every
implementation plan, task list, and code review MUST verify compliance with this constitution.
Complexity, exceptions, or deferred compliance MUST be documented explicitly and approved during
review.

**Version**: 1.0.0 | **Ratified**: 2026-04-04 | **Last Amended**: 2026-04-04

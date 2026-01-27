---
description: Update the structure of the codebase.
agent: build
model: anthropic/claude-3-5-sonnet-20241022
---

You are working in the repository root. Your task is to refresh and correct the Codex agent config file at:

`MindIxDb/.codex/agent.yaml`

## Goal

- Update **ONLY** the information that can drift over time (project structure, detected layers/files, responsibilities, conventions, tooling notes).
- Preserve intent and constraints. Do not change business logic or code unless strictly necessary to make the file accurate.

## Hard rules

- Do **NOT** modify any application source code (`*.cs`) unless you discover the `agent.yaml` contains clearly wrong paths/names that can only be fixed by verifying in code comments (this should almost never happen). The expected outcome is a config-only change.
- Keep Clean Architecture layering: **Api -> Application -> Domain -> Infrastructure -> Persistence -> Shared**.
- Never introduce references from **Domain** to other layers.
- Do not rename public types/endpoints/DTOs/routes.
- Do not change DB schema/migrations/auth/security/secrets handling.
- Never hardcode secrets.
- Keep `ReqDto`/`ResDto` conventions.
- Keep SQL safety rules.

## What to update inside `agent.yaml`

### 1) `context.project.root_structure`

- Re-scan the repository and rebuild the tree so it matches the actual current folders/files.
- Include only meaningful files/folders (controllers, services, interfaces, DTOs, entities, infra adapters, dbcontext, migrations, shared utils, solution/root files).
- Keep formatting consistent with existing indentation and style.

### 2) `context.layer_responsibilities`

- Keep the same responsibilities list, but adjust wording if there are new modules (e.g., if `Persistence` exists, confirm; if `Tests` has real files, reflect it).

### 3) `context.layer_map_with_subcategories`

Re-generate this section from the current codebase:

- For each layer (**Api/Application/Domain/Infrastructure/Persistence/Shared/Tests**), list categories:
    - Controllers
    - Services
    - Interfaces
    - DTOs
    - Entities
    - Repositories
    - Validators
    - Middlewares
    - Enums
    - ValueObjects
    - Utils
- Under each category, list the actual file paths present.
- Remove `"None"` if a category now has files; add `"None"` if the category is empty.
- Ensure `Shared` is not duplicated under `Infrastructure` (fix that if it currently happens).

### 4) `context.conventions` and `coding.dotnet / efcore / shell`

Validate what’s actually used:

- Target framework from `*.csproj` (e.g., `net8.0`).
- Confirm `User.Id` type usage (`Guid`) and note only if verifiable in code.
- Confirm repository interface method set matches code.
- Update only if you can verify from the repo.

### 5) `safety.filesystem.deny`

- Keep existing deny list; only add patterns if the repo clearly contains additional sensitive files.
- Do not remove existing deny patterns.

## Process (must follow)

1. Open and read `MindIxDb/.codex/agent.yaml`.
2. Scan the repository structure (filesystem find/list). Prefer:
    - `ls`, `find` for structure
    - `rg` (ripgrep) if available to confirm conventions (e.g., DTO suffixes, `User.Id` type), otherwise use `find` + `cat`.
3. Verify build metadata:
    - Read `MindIxDb/*.csproj` and `global.json` to confirm target framework.
4. Update the YAML accordingly with minimal diff:
    - Change only sections described above.
    - Preserve keys order and formatting style.
5. Validate YAML is well-formed:
    - No tabs, consistent indentation.
6. Output:
    - Provide a short summary of what changed (bullets).
    - Show a unified diff for `MindIxDb/.codex/agent.yaml` only.

## Commands you may run (prefer these)

- `ls`, `find`, `cat`, `sed`, `awk`
- `dotnet build` (optional; only if needed for verification, do not waste time)
- `dotnet test` (optional; same)

## Do NOT run

- `dotnet ef database update`
- any command that prints secrets or reads denied files

## Acceptance criteria

- `agent.yaml` accurately matches the repository structure and current layer mapping.
- No other files modified.
- The updated `root_structure` and `layer_map_with_subcategories` reflect reality (no stale paths).

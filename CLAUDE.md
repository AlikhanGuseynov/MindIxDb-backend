# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Development Commands

```bash
# Restore dependencies
dotnet restore

# Build solution
dotnet build

# Run the API (from MindIxDb folder)
dotnet run --project MindIxDb

# Run tests
dotnet test

# Run a single test
dotnet test --filter "FullyQualifiedName~TestClassName.TestMethodName"

# Add EF Core migration
dotnet ef migrations add MigrationName --project MindIxDb

# Apply migrations
dotnet ef database update --project MindIxDb
```

The API runs on `http://localhost:5135` by default.

## Architecture Overview

This is an ASP.NET Core 8 Web API implementing **Clean Architecture** with strict layer separation:

```
src/
├── Api/              # Controllers, SignalR Hubs, Middlewares, DI extensions
├── Application/      # Services, Interfaces, DTOs, Action Handlers, AutoMapper profiles
├── Domain/           # Entities, Enums, Value Objects (pure business logic)
├── Infrastructure/   # DbContext, Repositories, SQL Engines, AI Providers
└── Shared/           # Cross-cutting errors, exceptions, utils
```

**Critical architectural rules:**
- Domain layer MUST NOT reference Application/Infrastructure/Api layers
- Use async/await end-to-end for all I/O operations
- Never use blocking calls (.Result/.Wait())
- Avoid N+1 queries; use Include/ThenInclude or AsNoTracking for reads
- Use CustomException with CustomError for business logic errors
- Never hardcode secrets; use configuration and environment variables

### Key Design Patterns

- **Repository Pattern**: `IGenericRepository<T>` for CRUD operations
- **Strategy Pattern**: `IActionHandler` implementations for AI chat actions
- **Factory Pattern**: `AiProviderFactory`, `SqlExecutorFactory`, `SchemaReaderFactory`
- **HashID Encoding**: Public IDs are encoded via Hashids.net to prevent enumeration attacks

### Technology Stack

| Component | Technology |
|-----------|-----------|
| Framework | ASP.NET Core 8 |
| ORM | Entity Framework Core 8 + Dapper |
| Database | PostgreSQL (primary), MySQL, MSSQL support |
| Real-time | SignalR (`/hubs/chat`) |
| Auth | JWT Bearer + Refresh tokens |
| Password hashing | BCrypt |
| AI Providers | OpenAI, Gemini, DeepSeek |

## Domain Model

Core entities and relationships:

```
User ──── OrganizationMember ──── Organization
  │                                    │
  └───── ProjectMember ──────────── Project
  │                                    │
  └───── Chat ──────────────────────── ┤
  │        │                           │
  │     Message ── MessageStep         │
  │        │       MessagePart         │
  │                                    │
  └───── SavedScript ─────────────── ──┤
                                       │
                                   Database ──── Table ──── Column
```

## Chat Agent Orchestration

The system uses AI to orchestrate database queries via a step-based execution model:

**SignalR Message Flow:**
1. Client sends message via `ChatHub.SendMessage(hashChatId, text)`
2. `ChatMessageProcessor.HandleUserMessageAsync`:
   - Saves user message (Status=Success) and emits `newMessage`
   - Creates bot message (Status=Answering), persists, emits `newMessage`
   - Builds orchestration prompt with schema + safety rules
   - AI returns JSON plan with steps array
   - Executes steps sequentially via `IActionHandler` implementations
   - Persists `MessageStep` and `MessagePart` entities
   - Emits SignalR events: `stepStarted`, `messagePartAdded`, `stepCompleted`, `updateMessage`
   - Sets `Message.Answer` and Status (Success or Failed)

**Available Action Handlers:**
- `ExecuteSqlHandler`: Validates and executes SQL (SELECT only, auto-injects LIMIT)
- `BuildChartHandler`: Generates ECharts specs from query results
- `ExplainHandler`: AI explains query results
- `SummarizeHandler`: AI summarizes multiple steps
- `AnswerHandler`: AI generates direct text responses

**SQL Safety (SqlGuard):**
- Enforces SELECT/WITH statements only
- Blocks DML/DDL (UPDATE, DELETE, INSERT, ALTER, DROP, etc.)
- Blocks multi-statement SQL (semicolon checks)
- Auto-injects LIMIT if missing

## Configuration

Settings in `appsettings.json`:
- `ConnectionStrings:Default` - PostgreSQL connection for app database
- `Jwt:SecretKey`, `Jwt:Issuer`, `Jwt:Audience` - JWT configuration
- `System:BotUserId` - System bot user GUID (seeded at startup)
- `System:BaseUrl` - API base URL for absolute URLs
- `OpenAI:ApiKey`, `Gemini:ApiKey`, `DeepSeek:ApiKey` - AI provider keys

Target database credentials are stored base64-encoded in `Databases.PasswordEncrypted`.

## Key Implementation Details

### ID Encoding
All public-facing IDs (projects, chats, etc.) are encoded using `HashIdEncoder`. Controllers receive encoded IDs and decode them before passing to services.

### Access Control
`AccessGuard` service verifies user access to organizations, projects, and chats before operations.

### Naming Conventions
- DTOs: `*ReqDto` / `*ResDto` suffixes
- User IDs: `Guid` type
- Internal entity IDs: `long` (public IDs use HashIds encoding)
- Interfaces: `I*` prefix under `Application/Interfaces`
- PascalCase file/class naming throughout

## Development Rules

**When making changes:**
- Preserve Clean Architecture layering
- Small, incremental changes (if touching 8+ files, propose a plan first)
- Don't rename public types, endpoints, DTOs, or routes unless explicitly requested
- Don't modify database schema or migrations unless explicitly requested
- Don't modify auth/security logic unless explicitly requested
- Always add/adjust tests when changing business logic
- Prefer deterministic, safe code (no reflection hacks, no dynamic SQL without validation)

**Safety constraints:**
- Never delete files unless explicitly requested
- Never modify: `**/appsettings.Production.json`, `**/*.pfx`, `**/*.pem`, `**/*secrets*`
- Run `dotnet build` and `dotnet test` after non-trivial changes
- Never run `dotnet ef database update` unless explicitly requested

## Testing

`MindIxDb.Tests` uses xUnit with EF Core InMemory provider. Run tests after any business logic changes.

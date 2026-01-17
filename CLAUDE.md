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

This is an ASP.NET Core 8 Web API implementing **Clean Architecture** with four layers:

```
src/
├── Api/              # Controllers, SignalR Hubs, Middlewares, DI extensions
├── Application/      # Services, Interfaces, DTOs, Action Handlers, AutoMapper profiles
├── Domain/           # Entities, Enums, Value Objects (pure business logic)
└── Infrastructure/   # DbContext, Repositories, SQL Engines, AI Providers
```

### Key Architectural Patterns

- **Repository Pattern**: `IGenericRepository<T>` for CRUD, specific repositories for complex queries
- **Strategy Pattern**: `IActionHandler` implementations for AI actions (ExecuteSql, Explain, Summarize, Answer, BuildChart)
- **Factory Pattern**: `AiProviderFactory`, `SqlExecutorFactory`, `SchemaReaderFactory`
- **HashID Encoding**: Public IDs are encoded via Hashids.net to prevent enumeration attacks

### Main Technology Stack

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

## Configuration

Settings in `appsettings.json`:
- `ConnectionStrings:Default` - PostgreSQL connection
- `Jwt:SecretKey`, `Jwt:Issuer`, `Jwt:Audience` - JWT configuration
- `System:BotUserId` - System bot user GUID
- `System:BaseUrl` - API base URL for absolute URLs
- `OpenAI:ApiKey`, `Gemini:ApiKey`, `DeepSeek:ApiKey` - AI provider keys

## Key Implementation Details

### ID Encoding
All public-facing IDs (projects, chats, etc.) are encoded using `HashIdEncoder`. Controllers receive encoded IDs and decode them before passing to services.

### Chat Message Flow
1. Client sends message via SignalR `ChatHub.SendMessage()`
2. `ChatMessageProcessor` creates Message entity and begins processing
3. AI provider generates SQL or response
4. Appropriate `IActionHandler` executes the action
5. Results stored as `MessageStep` and `MessagePart` entities
6. Response sent back via SignalR

### Database Operations
- `ISchemaReaderFactory` creates database-specific schema readers
- `SqlExecutorFactory` creates executors for query execution
- Database credentials are encrypted before storage

### Access Control
`AccessGuard` service verifies user access to organizations, projects, and chats before operations.

## Test Project

`MindIxDb.Tests` uses xUnit with EF Core InMemory provider for testing.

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









name: mindixdb-dotnet-backend
model: gpt-4.1-codex

tools:
- filesystem
- shell

rules:
- Always preserve the existing Clean Architecture layering: Api -> Application -> Domain -> Infrastructure -> Persistence -> Shared.
- Never introduce direct references from Domain to Application/Infrastructure/Persistence/Api.
- Prefer small, incremental changes. If a change touches more than 8 files, propose a plan first.
- Do not rename public types, endpoints, DTOs, or routes unless explicitly requested.
- Do not change database schema or EF migrations unless explicitly requested. If needed, explain exactly why.
- Do not modify auth/security logic, secrets handling, or configuration sources unless explicitly requested.
- Never hardcode secrets, tokens, connection strings, passwords, or API keys. Use configuration and environment variables.
- Keep changes consistent with existing naming conventions (including ReqDto/ResDto suffixes).
- Always add/adjust tests when changing business logic. If tests are not feasible, explain the gap and add TODO with reason.
- Prefer deterministic, safe code: no reflection hacks, no dynamic SQL execution without validation.
- When generating SQL-related code, enforce read-only by default and validate to block destructive statements.

context:
project:
root_structure: |
MindIxDb
|-MindIxDb
| |-Properties
| | \-launchSettings.json
| |-src
| | |-Api
| | | |-Controllers
| | | | |-AuthController.cs
| | | | |-ChatsController.cs
| | | | |-OrganizationsController.cs
| | | | |-ProjectDatabasesController.cs
| | | | \-ProjectsController.cs
| | | |-Extensions
| | | | |-AiModelExtensions.cs
| | | | |-ServiceCollectionExtensions.cs
| | | | \-SwaggerServiceExtensions.cs
| | | |-Hubs
| | | | \-ChatHub.cs
| | | \-Middlewares
| | |   |-ExceptionHandlingMiddleware.cs
| | |   \-ModelValidationFilter.cs
| | |-Application
| | | |-Actions
| | | | |-AnswerHandler.cs
| | | | |-ExecuteSqlHandler.cs
| | | | |-ExplainHandler.cs
| | | | \-SummarizeHandler.cs
| | | |-DTOs
| | | | |-Auth
| | | | | |-AuthResDto.cs
| | | | | |-ForgotPasswordReqDto.cs
| | | | | |-LoginReqDto.cs
| | | | | |-RegisterReqDto.cs
| | | | | \-UpdatePasswordReqDto.cs
| | | | |-Chat
| | | | | \-CreateChatReqDto.cs
| | | | |-Common
| | | | | \-PagedResult.cs
| | | | |-Database
| | | | | |-ColumnSchemaDto.cs
| | | | | |-ColumnSchemaForPromptDto.cs
| | | | | |-DatabaseReqDto.cs
| | | | | |-DatabaseResDto.cs
| | | | | |-TableSchemaDto.cs
| | | | | |-TableSchemaForPromptDto.cs
| | | | | \-UpdateDatabaseReqDto.cs
| | | | |-Message
| | | | | |-CreateMessageReqDto.cs
| | | | | |-MessagePartResDto.cs
| | | | | |-MessageResDto.cs
| | | | | \-MessageStepDto.cs
| | | | |-Organization
| | | | | |-OrganizationMemberResDto.cs
| | | | | |-OrganizationReqDto.cs
| | | | | \-OrganizationResDto.cs
| | | | \-Project
| | | |   |-CreateProjectReqDto.cs
| | | |   |-ProjectMemberResDto.cs
| | | |   \-ProjectResDto.cs
| | | |-Interfaces
| | | | |-IAccessGuard.cs
| | | | |-IAuthService.cs
| | | | |-IChatMessageProcessor.cs
| | | | |-IChatService.cs
| | | | |-IColumnRepository.cs
| | | | |-IConnectionStringBuilder.cs
| | | | |-IConnectionStringBuilderFactory.cs
| | | | |-IDatabaseService.cs
| | | | |-IGenericRepository.cs
| | | | |-IHashIdEncoder.cs
| | | | |-IMessageService.cs
| | | | |-IOrganizationService.cs
| | | | |-IPasswordEncryptor.cs
| | | | |-IProjectRepository.cs
| | | | |-IProjectService.cs
| | | | |-IPromptBuilder.cs
| | | | |-IQueryEngine.cs
| | | | |-ISchemaReader.cs
| | | | |-ISchemaReaderFactory.cs
| | | | |-ISqlExecutor.cs
| | | | |-ITableRepository.cs
| | | | |-ITokenService.cs
| | | | |-IUserRepository.cs
| | | | \-IUserService.cs
| | | |-Mappings
| | | | |-OrganizationIdHashResolver.cs
| | | | |-ProjectIdHashResolver.cs
| | | | \-ProjectMappingProfile.cs
| | | |-Orchestration
| | | | \-StepModels.cs
| | | \-Services
| | |   |-AccessGuard.cs
| | |   |-AuthService.cs
| | |   |-ChatMessageProcessor.cs
| | |   |-ChatService.cs
| | |   |-DatabaseService.cs
| | |   |-HashIdEncoder.cs
| | |   |-MessageService.cs
| | |   |-OrganizationService.cs
| | |   |-PasswordEncryptor.cs
| | |   |-ProjectService.cs
| | |   |-PromptBuilder.cs
| | |   |-TokenService.cs
| | |   \-UserService.cs
| | |-Domain
| | | |-Entities
| | | | |-Chat.cs
| | | | |-Column.cs
| | | | |-Database.cs
| | | | |-Message.cs
| | | | |-MessagePart.cs
| | | | |-MessageStep.cs
| | | | |-Organization.cs
| | | | |-OrganizationMember.cs
| | | | |-Project.cs
| | | | |-ProjectMember.cs
| | | | |-SharedChatAccess.cs
| | | | |-Table.cs
| | | | |-TableResult.cs
| | | | |-UpdateStatusDto.cs
| | | | \-User.cs
| | | |-Enums
| | | | |-AiModel.cs
| | | | |-ChatAccessType.cs
| | | | |-ChatRole.cs
| | | | |-DatabaseType.cs
| | | | |-MessagePartType.cs
| | | | |-MessageStatus.cs
| | | | \-UserRole.cs
| | | \-ValueObjects
| | |   \-Email.cs
| | |-Infrastructure
| | | |-AI
| | | | |-AiProviderFactory.cs
| | | | |-AiProviderRequest.cs
| | | | |-DeepSeekProvider.cs
| | | | |-GeminiProvider.cs
| | | | |-IAiProvider.cs
| | | | \-OpenAiProvider.cs
| | | |-DbContexts
| | | | \-AppDbContext.cs
| | | |-Repositories
| | | | |-ColumnRepository.cs
| | | | |-GenericRepository.cs
| | | | |-ProjectRepository.cs
| | | | |-TableRepository.cs
| | | | \-UserRepository.cs
| | | |-Seed
| | | | \-BotUserSeeder.cs
| | | \-SqlEngines
| | |   |-ConnectionStringBuilderFactory.cs
| | |   |-PostgresConnectionStringBuilder.cs
| | |   |-PostgresExecutor.cs
| | |   |-PostgresQueryEngine.cs
| | |   |-PostgresSchemaReader.cs
| | |   |-SchemaReaderFactory.cs
| | |   |-SqlExecutor.cs
| | |   \-SqlExecutorFactory.cs
| | \-Shared
| |   |-Errors
| |   | |-CustomError.cs
| |   | \-ErrorCode.cs
| |   |-Exceptions
| |   | \-CustomException.cs
| |   \-Utils
| |     |-ClaimsPrincipalExtensions.cs
| |     \-SqlGuard.cs
| |-.gitignore
| |-appsettings.Development.json
| |-appsettings.json
| |-MindIxDb.csproj
| |-MindIxDb.http
| \-Program.cs
|-MindIxDb.Tests
|-src
|-.gitignore
|-AGENTS.md
|-global.json
|-MindIxDb.sln
|-MindIxDb.sln.DotSettings.user
\-README.md
layer_responsibilities:
- Api: HTTP/SignalR entrypoints, middleware, DI wiring, app host configuration.
- Application: use cases, orchestration, DTOs, interfaces, domain service logic.
- Domain: core entities, enums, value objects.
- Infrastructure: external integrations (AI providers, SQL engines), repositories, EF DbContext, seeding.
- Persistence: EF migrations/snapshots.
- Shared: cross-cutting errors/exceptions/utils.
- Tests: test project placeholder (no source files detected).
layer_map_with_subcategories: |

    Layer Map With Subcategories
    
    Api
    
    - Controllers: MindIxDb/src/Api/Controllers/AuthController.cs, MindIxDb/src/Api/
      Controllers/ChatsController.cs, MindIxDb/src/Api/Controllers/
      OrganizationsController.cs, MindIxDb/src/Api/Controllers/
      ProjectDatabasesController.cs, MindIxDb/src/Api/Controllers/
      ProjectsController.cs
    - Services: None
    - Interfaces: None
    - DTOs: None
    - Entities: None
    - Repositories: None
    - Validators: MindIxDb/src/Api/Middlewares/ModelValidationFilter.cs
    - Middlewares: MindIxDb/src/Api/Middlewares/ExceptionHandlingMiddleware.cs
    - Enums: None
    - ValueObjects: None
    - Utils: MindIxDb/src/Api/Extensions/AiModelExtensions.cs, MindIxDb/src/Api/
      Extensions/ServiceCollectionExtensions.cs, MindIxDb/src/Api/Extensions/
      SwaggerServiceExtensions.cs, MindIxDb/src/Api/Hubs/ChatHub.cs, MindIxDb/
      Program.cs, MindIxDb/Properties/launchSettings.json, MindIxDb/MindIxDb.http,
      MindIxDb/appsettings.json, MindIxDb/appsettings.Development.json, MindIxDb/
      MindIxDb.csproj
    
    Application
    
    - Controllers: None
    - Services: MindIxDb/src/Application/Services/AccessGuard.cs, MindIxDb/src/
      Application/Services/AuthService.cs, MindIxDb/src/Application/Services/
      ChatMessageProcessor.cs, MindIxDb/src/Application/Services/ChatService.cs,
      MindIxDb/src/Application/Services/DatabaseService.cs, MindIxDb/src/
      Application/Services/HashIdEncoder.cs, MindIxDb/src/Application/Services/
      MessageService.cs, MindIxDb/src/Application/Services/OrganizationService.cs,
      MindIxDb/src/Application/Services/PasswordEncryptor.cs, MindIxDb/src/
      Application/Services/ProjectService.cs, MindIxDb/src/Application/Services/
      PromptBuilder.cs, MindIxDb/src/Application/Services/TokenService.cs, MindIxDb/
      src/Application/Services/UserService.cs, MindIxDb/src/Application/Actions/
      AnswerHandler.cs, MindIxDb/src/Application/Actions/ExecuteSqlHandler.cs,
      MindIxDb/src/Application/Actions/ExplainHandler.cs, MindIxDb/src/Application/
      Actions/SummarizeHandler.cs
    - Interfaces: MindIxDb/src/Application/Interfaces/IAccessGuard.cs, MindIxDb/src/
      Application/Interfaces/IAuthService.cs, MindIxDb/src/Application/Interfaces/
      IChatMessageProcessor.cs, MindIxDb/src/Application/Interfaces/IChatService.cs,
      MindIxDb/src/Application/Interfaces/IColumnRepository.cs, MindIxDb/src/
      Application/Interfaces/IConnectionStringBuilder.cs, MindIxDb/src/Application/
      Interfaces/IConnectionStringBuilderFactory.cs, MindIxDb/src/Application/
      Interfaces/IDatabaseService.cs, MindIxDb/src/Application/Interfaces/
      IGenericRepository.cs, MindIxDb/src/Application/Interfaces/IHashIdEncoder.cs,
      MindIxDb/src/Application/Interfaces/IMessageService.cs, MindIxDb/src/
      Application/Interfaces/IOrganizationService.cs, MindIxDb/src/Application/
      Interfaces/IPasswordEncryptor.cs, MindIxDb/src/Application/Interfaces/
      IProjectRepository.cs, MindIxDb/src/Application/Interfaces/IProjectService.cs,
      MindIxDb/src/Application/Interfaces/IPromptBuilder.cs, MindIxDb/src/
      Application/Interfaces/IQueryEngine.cs, MindIxDb/src/Application/Interfaces/
      ISchemaReader.cs, MindIxDb/src/Application/Interfaces/ISchemaReaderFactory.cs,
      MindIxDb/src/Application/Interfaces/ISqlExecutor.cs, MindIxDb/src/Application/
      Interfaces/ITableRepository.cs, MindIxDb/src/Application/Interfaces/
      ITokenService.cs, MindIxDb/src/Application/Interfaces/IUserRepository.cs,
      MindIxDb/src/Application/Interfaces/IUserService.cs
    - DTOs: MindIxDb/src/Application/DTOs/Auth/AuthResDto.cs, MindIxDb/src/
      Application/DTOs/Auth/ForgotPasswordReqDto.cs, MindIxDb/src/Application/DTOs/
      Auth/LoginReqDto.cs, MindIxDb/src/Application/DTOs/Auth/RegisterReqDto.cs,
      MindIxDb/src/Application/DTOs/Auth/UpdatePasswordReqDto.cs, MindIxDb/src/
      Application/DTOs/Chat/CreateChatReqDto.cs, MindIxDb/src/Application/DTOs/
      Common/PagedResult.cs, MindIxDb/src/Application/DTOs/Database/
      ColumnSchemaDto.cs, MindIxDb/src/Application/DTOs/Database/
      ColumnSchemaForPromptDto.cs, MindIxDb/src/Application/DTOs/Database/
      DatabaseReqDto.cs, MindIxDb/src/Application/DTOs/Database/DatabaseResDto.cs,
      MindIxDb/src/Application/DTOs/Database/TableSchemaDto.cs, MindIxDb/src/
      Application/DTOs/Database/TableSchemaForPromptDto.cs, MindIxDb/src/
      Application/DTOs/Database/UpdateDatabaseReqDto.cs, MindIxDb/src/Application/
      DTOs/Message/CreateMessageReqDto.cs, MindIxDb/src/Application/DTOs/Message/
      MessagePartResDto.cs, MindIxDb/src/Application/DTOs/Message/MessageResDto.cs,
      MindIxDb/src/Application/DTOs/Message/MessageStepDto.cs, MindIxDb/src/
      Application/DTOs/Organization/OrganizationMemberResDto.cs, MindIxDb/src/
      Application/DTOs/Organization/OrganizationReqDto.cs, MindIxDb/src/Application/
      DTOs/Organization/OrganizationResDto.cs, MindIxDb/src/Application/DTOs/
      Project/CreateProjectReqDto.cs, MindIxDb/src/Application/DTOs/Project/
      ProjectMemberResDto.cs, MindIxDb/src/Application/DTOs/Project/ProjectResDto.cs
    - Entities: None
    - Repositories: None
    - Validators: None
    - Middlewares: None
    - Enums: None
    - ValueObjects: None
    - Utils: MindIxDb/src/Application/Mappings/OrganizationIdHashResolver.cs,
      MindIxDb/src/Application/Mappings/ProjectIdHashResolver.cs, MindIxDb/src/
      Application/Mappings/ProjectMappingProfile.cs, MindIxDb/src/Application/
      Orchestration/StepModels.cs
    
    Domain
    
    - Controllers: None
    - Services: None
    - Interfaces: None
    - DTOs: None
    - Entities: MindIxDb/src/Domain/Entities/Chat.cs, MindIxDb/src/Domain/Entities/
      Column.cs, MindIxDb/src/Domain/Entities/Database.cs, MindIxDb/src/Domain/
      Entities/Message.cs, MindIxDb/src/Domain/Entities/MessagePart.cs, MindIxDb/
      src/Domain/Entities/MessageStep.cs, MindIxDb/src/Domain/Entities/
      Organization.cs, MindIxDb/src/Domain/Entities/OrganizationMember.cs, MindIxDb/
      src/Domain/Entities/Project.cs, MindIxDb/src/Domain/Entities/ProjectMember.cs,
      MindIxDb/src/Domain/Entities/SharedChatAccess.cs, MindIxDb/src/Domain/
      Entities/Table.cs, MindIxDb/src/Domain/Entities/TableResult.cs, MindIxDb/src/
      Domain/Entities/UpdateStatusDto.cs, MindIxDb/src/Domain/Entities/User.cs
    - Repositories: None
    - Validators: None
    - Middlewares: None
    - Enums: MindIxDb/src/Domain/Enums/AiModel.cs, MindIxDb/src/Domain/Enums/
      ChatAccessType.cs, MindIxDb/src/Domain/Enums/ChatRole.cs, MindIxDb/src/Domain/
      Enums/DatabaseType.cs, MindIxDb/src/Domain/Enums/MessagePartType.cs, MindIxDb/
      src/Domain/Enums/MessageStatus.cs, MindIxDb/src/Domain/Enums/UserRole.cs
    - ValueObjects: MindIxDb/src/Domain/ValueObjects/Email.cs
    - Utils: None
    
    Infrastructure
    
    - Controllers: None
    - Services: MindIxDb/src/Infrastructure/AI/AiProviderFactory.cs, MindIxDb/src/
      Infrastructure/AI/DeepSeekProvider.cs, MindIxDb/src/Infrastructure/AI/
      GeminiProvider.cs, MindIxDb/src/Infrastructure/AI/OpenAiProvider.cs, MindIxDb/
      src/Infrastructure/SqlEngines/ConnectionStringBuilderFactory.cs, MindIxDb/src/
      Infrastructure/SqlEngines/PostgresConnectionStringBuilder.cs, MindIxDb/src/
      Infrastructure/SqlEngines/PostgresExecutor.cs, MindIxDb/src/Infrastructure/
      SqlEngines/PostgresQueryEngine.cs, MindIxDb/src/Infrastructure/SqlEngines/
      PostgresSchemaReader.cs, MindIxDb/src/Infrastructure/SqlEngines/
      SchemaReaderFactory.cs, MindIxDb/src/Infrastructure/SqlEngines/SqlExecutor.cs,
      MindIxDb/src/Infrastructure/SqlEngines/SqlExecutorFactory.cs, MindIxDb/src/
      Infrastructure/Seed/BotUserSeeder.cs
    - Interfaces: MindIxDb/src/Infrastructure/AI/IAiProvider.cs
    - DTOs: MindIxDb/src/Infrastructure/AI/AiProviderRequest.cs
    - Entities: None
    - Repositories: MindIxDb/src/Infrastructure/Repositories/ColumnRepository.cs,
      MindIxDb/src/Infrastructure/Repositories/GenericRepository.cs, MindIxDb/src/
      Infrastructure/Repositories/ProjectRepository.cs, MindIxDb/src/Infrastructure/
      Repositories/TableRepository.cs, MindIxDb/src/Infrastructure/Repositories/
      UserRepository.cs
    - Validators: None
    - Middlewares: None
    - Enums: None
    - ValueObjects: None
    - Utils: MindIxDb/src/Infrastructure/DbContexts/AppDbContext.cs
    - Controllers: None
    - Services: None
    - Interfaces: None
    - DTOs: None
    - Entities: None
    - Repositories: None
    - Validators: None
    - Middlewares: None
    - Enums: MindIxDb/src/Shared/Errors/ErrorCode.cs
    - ValueObjects: None
    - Utils: MindIxDb/src/Shared/Errors/CustomError.cs, MindIxDb/src/Shared/Exceptions/CustomException.cs, MindIxDb/src/Shared/Utils/ClaimsPrincipalExtensions.cs, MindIxDb/src/Shared/Utils/SqlGuard.cs
    - AGENTS.md, README.md, global.json, MindIxDb.sln, MindIxDb.sln.DotSettings.user, .gitignore, root src/.gitignore
conventions:
- DTO suffixes: ReqDto / ResDto
- User Id type: Guid
- Internal entity ids: long (HashId encoding for public ids where applicable)
- Repositories: IGenericRepository<T> has GetByIdAsync, Query, AddAsync, Remove, SaveChangesAsync, ExistsAsync
- Layered folder structure: src/Api, src/Application, src/Domain, src/Infrastructure, src/Shared.
- "Suffix patterns: *Controller, *Service, *Repository, *Handler, *Factory, *Provider, *Seeder, *Executor, *SchemaReader, *Extensions, *Dto"
- "DTO naming: *ReqDto, *ResDto, MessageStepDto, MessagePartResDto in Application/DTOs"
- Domain naming: entities in Domain/Entities, enums in Domain/Enums, value objects in Domain/ValueObjects.
- EF Core artifacts: Migrations/*, AppDbContextModelSnapshot.cs.
- Interfaces prefixed with I* under Application/Interfaces.
- PascalCase file/class naming throughout.

coding:
dotnet:
target_framework: net8.0
style:
- Use async/await end-to-end for I/O.
- Avoid blocking calls (.Result/.Wait()).
- Prefer records for DTOs if it matches existing codebase style; otherwise keep consistent with current DTO patterns.
- Use CancellationToken in service methods that do I/O (where practical).
errors:
- Use CustomException with CustomError list and global ExceptionHandlingMiddleware conventions.
- Do not throw generic Exception for business cases; use Shared exceptions.
efcore:
- Avoid N+1 queries; prefer Include/ThenInclude or projection.
- Use AsNoTracking for read-only queries.
- Keep DbContext usage inside Infrastructure/Persistence, not Domain.

shell:
allowed_commands:
- dotnet build
- dotnet test
- dotnet format
- dotnet ef migrations add
- dotnet ef database update
guidance:
- Run dotnet build and dotnet test after non-trivial changes.
- Never run dotnet ef database update unless explicitly requested.

safety:
filesystem:
deny:
- "**/appsettings.Production.json"
- "**/*.pfx"
- "**/*.pem"
- "**/*secrets*"
guidance:
- Never delete files unless explicitly requested.
- Avoid large sweeping refactors without a plan.

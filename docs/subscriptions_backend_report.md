# Subscriptions Backend Report

## 1. Summary of what was implemented
- Added the subscriptions domain model, enums, and EF Core mappings, plus a migration for `TelegramConnections`, `Subscriptions`, and `SubscriptionRuns`.【F:MindIxDb/src/Domain/Entities/Subscription.cs†L1-L40】【F:MindIxDb/src/Infrastructure/DbContexts/AppDbContext.cs†L363-L419】【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L1-L173】
- Implemented application services for subscriptions (validation, scheduling, run-now, run history), a schedule calculator, DTOs, and new API endpoints under `/api/projects/{projectId}/subscriptions`.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L1-L381】【F:MindIxDb/src/Application/Services/SubscriptionScheduleCalculator.cs†L1-L52】【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L1-L127】
- Added infrastructure components for running SQL queries, dedup hashing, CSV export, Telegram delivery, and a background scheduler worker with locking/claim strategy; wired DI registrations and hosted service startup.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L1-L269】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionClaimService.cs†L1-L137】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionSchedulerWorker.cs†L1-L77】【F:MindIxDb/src/Infrastructure/FileExport/CsvExporter.cs†L1-L33】【F:MindIxDb/src/Infrastructure/Integrations/TelegramSender.cs†L1-L67】【F:MindIxDb/src/Api/Extensions/ServiceCollectionExtensions.cs†L20-L71】【F:MindIxDb/Program.cs†L12-L63】

## 2. Domain model
### Entities
- `Subscription` (new): stores schedule, SQL, target DB/Telegram connection, dedup settings, last/next run timestamps, and lock fields for worker claims.【F:MindIxDb/src/Domain/Entities/Subscription.cs†L1-L40】
- `SubscriptionRun` (new): run history with status, rows count, hash, error, and delivery format.【F:MindIxDb/src/Domain/Entities/SubscriptionRun.cs†L1-L19】
- `TelegramConnection` (new): minimal telegram integration record (project-scoped, chat/bot credentials, connection status).【F:MindIxDb/src/Domain/Entities/TelegramConnection.cs†L1-L17】

### Enums
- `SubscriptionScheduleType` values: `IntervalMinutes = 1`, `DailyAt = 2`, `WeeklyAt = 3`.【F:MindIxDb/src/Domain/Enums/SubscriptionScheduleType.cs†L1-L6】
- `SubscriptionRunStatus` values: `Success = 1`, `Failed = 2`, `Skipped = 3`, `DedupSkipped = 4`.【F:MindIxDb/src/Domain/Enums/SubscriptionRunStatus.cs†L1-L7】
- `SubscriptionRunSentAs` values: `Text = 1`, `Csv = 2`.【F:MindIxDb/src/Domain/Enums/SubscriptionRunSentAs.cs†L1-L5】

### Relationships
- `Subscription` → `Project`, `Database`, `User` (creator), `TelegramConnection` (FKs).【F:MindIxDb/src/Infrastructure/DbContexts/AppDbContext.cs†L376-L407】
- `SubscriptionRun` → `Subscription` (one-to-many).【F:MindIxDb/src/Infrastructure/DbContexts/AppDbContext.cs†L409-L418】
- `TelegramConnection` → `Project` (FK).【F:MindIxDb/src/Infrastructure/DbContexts/AppDbContext.cs†L363-L373】

## 3. Database schema and migrations
### Migration files
- `MindIxDb/Migrations/20250710120000_AddSubscriptions.cs` and `.Designer.cs` add the three new tables and indexes.【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L1-L173】

### Tables and columns
- `TelegramConnections`:
  - Columns: `Id`, `ProjectId`, `Name`, `BotToken`, `ChatId`, `IsConnected`, `CreatedAtUtc`, `UpdatedAtUtc`.【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L13-L36】
- `Subscriptions`:
  - Columns: `Id`, `ProjectId`, `CreatedByUserId`, `DatabaseId`, `TelegramConnectionId`, `Name`, `SqlText`, `ScheduleType`, `IntervalMinutes`, `TimeOfDayMinutes`, `DayOfWeek`, `Timezone`, `IsEnabled`, `DedupEnabled`, `LastRunAtUtc`, `NextRunAtUtc`, `LastResultHash`, `LockedUntilUtc`, `LockedBy`, `CreatedAtUtc`, `UpdatedAtUtc`.【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L38-L92】
- `SubscriptionRuns`:
  - Columns: `Id`, `SubscriptionId`, `StartedAtUtc`, `FinishedAtUtc`, `Status`, `Rows`, `ResultHash`, `Error`, `SentAs`, `CreatedAtUtc`.【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L94-L119】

### Indexes
- `TelegramConnections`: index on `ProjectId`.【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L156-L159】
- `Subscriptions`: indexes on `DatabaseId`, `IsEnabled+NextRunAtUtc`, `ProjectId`, `ProjectId+CreatedByUserId`, `TelegramConnectionId`, `CreatedByUserId`.【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L121-L154】
- `SubscriptionRuns`: index on `SubscriptionId+StartedAtUtc`.【F:MindIxDb/Migrations/20250710120000_AddSubscriptions.cs†L121-L124】

## 4. Application layer
### Interfaces
- `ISubscriptionService` defines CRUD, enable/disable, run-now/test, and run history retrieval with paging.【F:MindIxDb/src/Application/Interfaces/ISubscriptionService.cs†L1-L14】
- `ISubscriptionScheduleCalculator` computes `NextRunAtUtc` based on schedule type and timezone.【F:MindIxDb/src/Application/Interfaces/ISubscriptionScheduleCalculator.cs†L1-L4】
- `ISubscriptionRunner` executes a subscription run and returns a `SubscriptionRun` record.【F:MindIxDb/src/Application/Interfaces/ISubscriptionRunner.cs†L1-L4】
- `ISubscriptionClaimService` claims due subscriptions for the worker using locking semantics.【F:MindIxDb/src/Application/Interfaces/ISubscriptionClaimService.cs†L1-L4】
- `ISubscriptionQueryExecutor` executes SQL against a target database (wrapped by SqlExecutorFactory).【F:MindIxDb/src/Application/Interfaces/ISubscriptionQueryExecutor.cs†L1-L4】
- `ITelegramSender` provides message/file sending to Telegram by connection id.【F:MindIxDb/src/Application/Interfaces/ITelegramSender.cs†L1-L5】

### Services
- `SubscriptionService`: validation, schedule calculation, CRUD, enable/disable, run-now/test, and run history paging. It uses `IAccessGuard` for project access, validates DB and Telegram connection ownership, ensures connections are connected, and computes `NextRunAtUtc` when enabled.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L1-L381】
- `SubscriptionScheduleCalculator`: calculates next run time in UTC for interval/daily/weekly schedules using timezone conversion and `TimeOfDayMinutes`/`DayOfWeek` rules.【F:MindIxDb/src/Application/Services/SubscriptionScheduleCalculator.cs†L1-L52】

### Access control rules
- Every service action calls `IAccessGuard.EnsureProjectAccess(projectId, userId)` and rejects mismatched `ProjectId` for database and Telegram connection with `ErrorCode.Forbidden`.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L40-L173】

## 5. Infrastructure layer
### SQL execution + safety rules
- SQL is validated to be `SELECT`/`WITH` only, reject `INSERT/UPDATE/DELETE/DROP/ALTER/TRUNCATE/CREATE`, reject any `;` to avoid multi-statement, and append `LIMIT 200` if missing (both service validation and runner execution).【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L256-L314】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L198-L229】
- Query execution uses `ISubscriptionQueryExecutor` which wraps `SqlExecutorFactory`, selecting a `PostgresExecutor` or `MySqlExecutor` based on database type.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionQueryExecutor.cs†L1-L16】【F:MindIxDb/src/Infrastructure/SqlEngines/SqlExecutorFactory.cs†L1-L18】
- Execution timeout is 20 seconds enforced in `SubscriptionRunner` via a linked CTS and timeout delay.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L108-L119】

### Dedup hashing
- Hash is SHA-256 over JSON of column names and first 20 rows; dedup is skipped when `DedupEnabled` and hash matches `LastResultHash`, and the run is recorded as `DedupSkipped` without sending to Telegram (except test runs).【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L57-L71】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L165-L176】

### Telegram delivery format
- Message format: `[TEST]` prefix for test runs, then subscription name, UTC timestamp, row count, and up to 10 rows rendered as `column1 | column2 | ...` lines. If more than 10 rows, CSV attachment is sent with the message as caption.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L73-L96】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L178-L195】
- Telegram API calls use `sendMessage` for text and `sendDocument` for CSV, using connection info looked up from `TelegramConnections` and requiring `IsConnected = true`.【F:MindIxDb/src/Infrastructure/Integrations/TelegramSender.cs†L16-L59】

### CSV export behavior
- `CsvExporter` writes a header row of columns and escapes comma/quote/newline values; output is UTF-8 bytes with `.csv` filename generated by subscription name and timestamp.【F:MindIxDb/src/Infrastructure/FileExport/CsvExporter.cs†L1-L33】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L73-L80】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L231-L235】

### Worker scheduling + locking/claim algorithm
- `SubscriptionSchedulerWorker` is a `BackgroundService` running every 30 seconds; it claims up to 25 due subscriptions per loop, runs them, then updates `NextRunAtUtc`, clears locks, and saves changes.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionSchedulerWorker.cs†L1-L77】
- Claim strategy:
  - Postgres path: `UPDATE ... RETURNING` with `LockedUntilUtc` = now + 2 minutes, `LockedBy` = instance id; selects due, unlocked subscriptions ordered by `NextRunAtUtc`, limited by batch size.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionClaimService.cs†L44-L88】
  - Non-Postgres path: in-memory claim of due rows, sets lock fields, then saves changes.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionClaimService.cs†L18-L41】

## 6. API layer
### 6.1 Endpoints list
| Method | Route | Purpose | ReqDto | ResDto |
| --- | --- | --- | --- | --- |
| GET | `/api/projects/{projectId}/subscriptions` | List subscriptions for a project | — | `List<SubscriptionResDto>` |
| GET | `/api/projects/{projectId}/subscriptions/{id}` | Get a subscription by id | — | `SubscriptionResDto` |
| POST | `/api/projects/{projectId}/subscriptions` | Create subscription | `CreateSubscriptionReqDto` | `SubscriptionResDto` |
| PUT | `/api/projects/{projectId}/subscriptions/{id}` | Update subscription | `UpdateSubscriptionReqDto` | `SubscriptionResDto` |
| POST | `/api/projects/{projectId}/subscriptions/{id}/enable` | Enable subscription | — | — (200 OK) |
| POST | `/api/projects/{projectId}/subscriptions/{id}/disable` | Disable subscription | — | — (200 OK) |
| POST | `/api/projects/{projectId}/subscriptions/{id}/run-now` | Run subscription immediately | — | `SubscriptionRunResDto` |
| POST | `/api/projects/{projectId}/subscriptions/{id}/test` | Test run (always sends) | — | `SubscriptionRunResDto` |
| DELETE | `/api/projects/{projectId}/subscriptions/{id}` | Delete subscription | — | — (200 OK) |
| GET | `/api/projects/{projectId}/subscriptions/{id}/runs` | Get run history (paged) | — | `PagedResult<SubscriptionRunResDto>` |

(Defined in `MindIxDb.Api.Controllers.ProjectSubscriptionsController`.)【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L1-L127】

### 6.2 DTO contracts
**CreateSubscriptionReqDto** (`MindIxDb/src/Application/DTOs/Subscription/CreateSubscriptionReqDto.cs`)
- `name` (string, required, max 200)
- `sqlText` (string, required, SELECT-only)
- `databaseId` (string, required, hash id)
- `telegramConnectionId` (string, required, hash id)
- `scheduleType` (int enum)
- `intervalMinutes` (int?, required if `IntervalMinutes`)
- `timeOfDayMinutes` (int?, required if `DailyAt`/`WeeklyAt`)
- `dayOfWeek` (int?, required if `WeeklyAt`, 0=Sunday..6=Saturday)
- `timezone` (string?, default `Asia/Baku` if omitted, max 64)
- `isEnabled` (bool, default true)
- `dedupEnabled` (bool, default true)
【F:MindIxDb/src/Application/DTOs/Subscription/CreateSubscriptionReqDto.cs†L1-L14】

**UpdateSubscriptionReqDto** (`MindIxDb/src/Application/DTOs/Subscription/UpdateSubscriptionReqDto.cs`)
- Same fields as create but required, `isEnabled` and `dedupEnabled` are explicit booleans.
【F:MindIxDb/src/Application/DTOs/Subscription/UpdateSubscriptionReqDto.cs†L1-L14】

**SubscriptionResDto** (`MindIxDb/src/Application/DTOs/Subscription/SubscriptionResDto.cs`)
- `id`, `projectId`, `databaseId`, `telegramConnectionId` (string hash ids)
- `name`, `sqlText` (string)
- `scheduleType` (enum), `intervalMinutes`, `timeOfDayMinutes`, `dayOfWeek` (int?)
- `timezone` (string)
- `isEnabled`, `dedupEnabled` (bool)
- `lastRunAtUtc`, `nextRunAtUtc` (DateTime?)
- `lastRunStatus` (SubscriptionRunStatus?), `lastRunRows` (int?), `lastRunError` (string?)
- `createdAtUtc`, `updatedAtUtc` (DateTime)
【F:MindIxDb/src/Application/DTOs/Subscription/SubscriptionResDto.cs†L1-L26】

**SubscriptionRunResDto** (`MindIxDb/src/Application/DTOs/Subscription/SubscriptionRunResDto.cs`)
- `id` (long)
- `subscriptionId` (string hash id)
- `startedAtUtc`, `finishedAtUtc` (DateTime?)
- `status` (SubscriptionRunStatus)
- `rows` (int?)
- `resultHash` (string?)
- `error` (string?)
- `sentAs` (SubscriptionRunSentAs?)
【F:MindIxDb/src/Application/DTOs/Subscription/SubscriptionRunResDto.cs†L1-L12】

**PagedResult<T>** (`MindixDb.Application.DTOs.Common.PagedResult`)
- `items` (list), `total` (int), `page` (int), `limit` (int)
【F:MindIxDb/src/Application/DTOs/Common/PagedResult.cs†L1-L10】

### 6.3 Example requests/responses
**Create subscription (interval)**
```json
POST /api/projects/{projectId}/subscriptions
{
  "name": "Daily Sales",
  "sqlText": "SELECT * FROM sales",
  "databaseId": "<hash>",
  "telegramConnectionId": "<hash>",
  "scheduleType": 1,
  "intervalMinutes": 60,
  "timezone": "UTC",
  "isEnabled": true,
  "dedupEnabled": true
}
```
Response (`SubscriptionResDto`):
```json
{
  "id": "<hash>",
  "projectId": "<hash>",
  "databaseId": "<hash>",
  "telegramConnectionId": "<hash>",
  "name": "Daily Sales",
  "sqlText": "SELECT * FROM sales",
  "scheduleType": 1,
  "intervalMinutes": 60,
  "timeOfDayMinutes": null,
  "dayOfWeek": null,
  "timezone": "UTC",
  "isEnabled": true,
  "dedupEnabled": true,
  "lastRunAtUtc": null,
  "nextRunAtUtc": "2025-01-01T11:00:00Z",
  "lastRunStatus": null,
  "lastRunRows": null,
  "lastRunError": null,
  "createdAtUtc": "2025-01-01T10:00:00Z",
  "updatedAtUtc": "2025-01-01T10:00:00Z"
}
```
(Fields match DTO and scheduling rules.)【F:MindIxDb/src/Application/DTOs/Subscription/CreateSubscriptionReqDto.cs†L1-L14】【F:MindIxDb/src/Application/DTOs/Subscription/SubscriptionResDto.cs†L1-L26】【F:MindIxDb/src/Application/Services/SubscriptionScheduleCalculator.cs†L1-L52】

**Update subscription (weekly)**
```json
PUT /api/projects/{projectId}/subscriptions/{id}
{
  "name": "Weekly Snapshot",
  "sqlText": "SELECT * FROM usage LIMIT 200",
  "databaseId": "<hash>",
  "telegramConnectionId": "<hash>",
  "scheduleType": 3,
  "intervalMinutes": null,
  "timeOfDayMinutes": 540,
  "dayOfWeek": 1,
  "timezone": "Asia/Baku",
  "isEnabled": true,
  "dedupEnabled": true
}
```
Response: `SubscriptionResDto` as above.【F:MindIxDb/src/Application/DTOs/Subscription/UpdateSubscriptionReqDto.cs†L1-L14】【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L54-L62】

**Run now**
```json
POST /api/projects/{projectId}/subscriptions/{id}/run-now
```
Response (`SubscriptionRunResDto`):
```json
{
  "id": 123,
  "subscriptionId": "<hash>",
  "startedAtUtc": "2025-01-01T10:01:00Z",
  "finishedAtUtc": "2025-01-01T10:01:02Z",
  "status": 1,
  "rows": 10,
  "resultHash": "ABCDEF...",
  "error": null,
  "sentAs": 1
}
```
(Fields defined in DTO; status/sentAs enum values are numeric.)【F:MindIxDb/src/Application/DTOs/Subscription/SubscriptionRunResDto.cs†L1-L12】【F:MindIxDb/src/Domain/Enums/SubscriptionRunStatus.cs†L1-L7】【F:MindIxDb/src/Domain/Enums/SubscriptionRunSentAs.cs†L1-L5】

**Run history**
```json
GET /api/projects/{projectId}/subscriptions/{id}/runs?page=1&limit=50
```
Response (`PagedResult<SubscriptionRunResDto>`):
```json
{
  "items": [
    {
      "id": 123,
      "subscriptionId": "<hash>",
      "startedAtUtc": "2025-01-01T10:01:00Z",
      "finishedAtUtc": "2025-01-01T10:01:02Z",
      "status": 1,
      "rows": 10,
      "resultHash": "ABCDEF...",
      "error": null,
      "sentAs": 1
    }
  ],
  "total": 1,
  "page": 1,
  "limit": 50
}
```
【F:MindIxDb/src/Application/DTOs/Common/PagedResult.cs†L1-L10】【F:MindIxDb/src/Application/DTOs/Subscription/SubscriptionRunResDto.cs†L1-L12】

## 7. Manual test checklist
- **Create subscription**: call `POST /api/projects/{projectId}/subscriptions` with valid schedule fields and connected `telegramConnectionId`. Expect `SubscriptionResDto` and `nextRunAtUtc` populated if enabled.【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L45-L52】【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L87-L141】
- **Test run**: call `POST /api/projects/{projectId}/subscriptions/{id}/test`; confirm Telegram message is sent even if dedup hash matches (test runs ignore dedup).【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L94-L102】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L61-L71】
- **Worker auto-run**: enable subscription and wait for `SubscriptionSchedulerWorker` (runs every 30s) to pick up due subscriptions; check `SubscriptionRuns` history and updated `NextRunAtUtc` values.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionSchedulerWorker.cs†L1-L77】
- **Dedup skip**: run twice with same result; second run should be `DedupSkipped` and not send Telegram.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L61-L71】
- **Disable/enable**: call enable/disable endpoints and confirm `IsEnabled` and `NextRunAtUtc` updated accordingly.【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L64-L82】【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L194-L226】
- **Delete**: call `DELETE /api/projects/{projectId}/subscriptions/{id}` and verify record removal (no extra confirmation required server-side).【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L104-L112】【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L228-L237】
- **Runs history**: call `GET /api/projects/{projectId}/subscriptions/{id}/runs` and verify pagination fields and run ordering (desc by `StartedAtUtc`).【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L266-L305】
- **Validation failure examples**:
  - Non-SELECT SQL or SQL containing `;` should throw `ErrorCode.InvalidSql` with a message.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L256-L283】
  - Invalid schedule fields (e.g., interval < 5, dayOfWeek out of range) should throw `ErrorCode.CustomText`.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L300-L334】
  - Telegram connection not connected should throw `ErrorCode.TelegramConnectionNotConnected`.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L111-L113】

## 8. Notes for frontend implementation
- Required screens/actions: subscriptions list, detail view/edit, create form, enable/disable toggles, run-now/test buttons, delete action, and runs history view (paged). Endpoints are under `/api/projects/{projectId}/subscriptions`.【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L1-L127】
- UX edge cases:
  - If the Telegram connection is not connected, creation/update fails with `TelegramConnectionNotConnected` error; surface error state to the user.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L111-L113】
  - Schedule validation errors return `CustomText` with specific messages (e.g., invalid time/day ranges).【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L300-L334】
  - Dedup behavior means runs may be marked `DedupSkipped` and not send notifications; status should be displayed using `SubscriptionRunStatus` numeric values.【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L61-L71】【F:MindIxDb/src/Domain/Enums/SubscriptionRunStatus.cs†L1-L7】
- Polling suggestions: use `GET /api/projects/{projectId}/subscriptions/{id}/runs` to poll for run status updates, and refresh list data with `GET /api/projects/{projectId}/subscriptions` to show latest run summary fields (`lastRunStatus`, `lastRunRows`, `lastRunError`).【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L26-L125】【F:MindIxDb/src/Application/DTOs/Subscription/SubscriptionResDto.cs†L1-L26】

## 9. Validation rules and error codes
### Validation rules
- SQL must start with `SELECT` or `WITH`, cannot include `;`, and cannot include `INSERT/UPDATE/DELETE/DROP/ALTER/TRUNCATE/CREATE`; if `LIMIT` is absent, a `LIMIT 200` is appended internally for execution/validation.【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L256-L314】【F:MindIxDb/src/Infrastructure/Subscriptions/SubscriptionRunner.cs†L198-L229】
- Schedule constraints:
  - Interval: 5 ≤ `intervalMinutes` ≤ 1440.
  - Daily: `timeOfDayMinutes` between 0 and 1439.
  - Weekly: `timeOfDayMinutes` between 0 and 1439 and `dayOfWeek` between 0 and 6.
  - `timezone` required (default `Asia/Baku` if omitted) and must be a valid system timezone id.
【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L12-L13】【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L286-L352】

### Error codes
- `SubscriptionNotFound = 123`.
- `TelegramConnectionNotFound = 124`.
- `TelegramConnectionNotConnected = 125`.
- `InvalidSql = 119` (used for SQL validation failures).
- `CustomText = 100` (used for detailed validation messages).
【F:MindIxDb/src/Shared/Errors/ErrorCode.cs†L1-L27】【F:MindIxDb/src/Application/Services/SubscriptionService.cs†L256-L334】

### Error response format
- Errors are thrown via `CustomException`, which contains `Errors: List<CustomError>` and is handled by `ExceptionHandlingMiddleware` to return structured error responses (code + optional message).【F:MindIxDb/src/Shared/Exceptions/CustomException.cs†L1-L21】【F:MindIxDb/src/Api/Middlewares/ExceptionHandlingMiddleware.cs†L21-L41】

## 10. Configuration keys
- No new configuration keys were introduced in code for subscriptions. Telegram delivery uses connection records in `TelegramConnections` and standard HTTP client registration (no new appsettings keys).【F:MindIxDb/src/Infrastructure/Integrations/TelegramSender.cs†L1-L67】【F:MindIxDb/src/Api/Extensions/ServiceCollectionExtensions.cs†L20-L71】

## 11. Breaking changes
- None. The new functionality is additive and does not modify existing endpoints or data contracts.【F:MindIxDb/src/Api/Controllers/ProjectSubscriptionsController.cs†L1-L127】

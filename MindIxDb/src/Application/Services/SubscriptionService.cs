using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MindixDb.Application.DTOs.Common;
using mindixdb.Infrastructure.DbContexts;

public class SubscriptionService : ISubscriptionService
{
    private const int NameMaxLength = 200;
    private const int SqlLimit = 200;
    private const int MinIntervalMinutes = 5;
    private const int MaxIntervalMinutes = 1440;
    private const string DefaultTimezone = "Asia/Baku";
    private const int MaxTimezoneLength = 64;

    private static readonly Regex SelectOnly = new(@"^\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Forbidden = new(@"\b(INSERT|UPDATE|DELETE|DROP|ALTER|TRUNCATE|CREATE)\b",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex LimitRegex = new(@"\bLIMIT\s+\d+\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private readonly IAccessGuard _accessGuard;
    private readonly AppDbContext _db;
    private readonly IHashIdEncoder _hash;
    private readonly ISubscriptionRunner _runner;
    private readonly ISubscriptionScheduleCalculator _scheduleCalculator;

    public SubscriptionService(
        AppDbContext db,
        IAccessGuard accessGuard,
        IHashIdEncoder hash,
        ISubscriptionRunner runner,
        ISubscriptionScheduleCalculator scheduleCalculator)
    {
        _db = db;
        _accessGuard = accessGuard;
        _hash = hash;
        _runner = runner;
        _scheduleCalculator = scheduleCalculator;
    }

    public async Task<List<SubscriptionResDto>> GetListAsync(long projectId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var subscriptions = await _db.Subscriptions
            .AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .OrderByDescending(s => s.CreatedAtUtc)
            .ToListAsync();

        var ids = subscriptions.Select(s => s.Id).ToList();
        var latestRuns = await _db.SubscriptionRuns
            .AsNoTracking()
            .Where(r => ids.Contains(r.SubscriptionId))
            .GroupBy(r => r.SubscriptionId)
            .Select(g => g.OrderByDescending(r => r.StartedAtUtc).FirstOrDefault())
            .ToListAsync();

        var runLookup = latestRuns
            .Where(r => r != null)
            .ToDictionary(r => r!.SubscriptionId, r => r!);

        return subscriptions.Select(s =>
        {
            runLookup.TryGetValue(s.Id, out var lastRun);
            return ToDto(s, lastRun);
        }).ToList();
    }

    public async Task<SubscriptionResDto> GetByIdAsync(long projectId, long id, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var subscription = await _db.Subscriptions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id && s.ProjectId == projectId)
            ?? throw new CustomException(ErrorCode.SubscriptionNotFound);

        var lastRun = await _db.SubscriptionRuns
            .AsNoTracking()
            .Where(r => r.SubscriptionId == subscription.Id)
            .OrderByDescending(r => r.StartedAtUtc)
            .FirstOrDefaultAsync();

        return ToDto(subscription, lastRun);
    }

    public async Task<SubscriptionResDto> CreateAsync(long projectId, Guid userId, CreateSubscriptionReqDto dto)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        ValidateName(dto.Name);
        ValidateSql(dto.SqlText);

        var timezone = NormalizeTimezone(dto.Timezone);
        ValidateSchedule(dto.ScheduleType, dto.IntervalMinutes, dto.TimeOfDayMinutes, dto.DayOfWeek, timezone);

        var databaseId = _hash.Decode(dto.DatabaseId);
        var database = await _db.Databases.AsNoTracking().FirstOrDefaultAsync(d => d.Id == databaseId)
                       ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        if (database.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        var connectionId = _hash.Decode(dto.TelegramConnectionId);
        var connection = await _db.TelegramConnections.AsNoTracking()
                            .FirstOrDefaultAsync(c => c.Id == connectionId)
                         ?? throw new CustomException(ErrorCode.TelegramConnectionNotFound);

        if (connection.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        if (!connection.IsConnected)
            throw new CustomException(ErrorCode.TelegramConnectionNotConnected);

        await EnsureIntegrationConnectionScopeAsync(connection, projectId);

        var now = DateTime.UtcNow;
        var subscription = new Subscription
        {
            ProjectId = projectId,
            CreatedByUserId = userId,
            DatabaseId = databaseId,
            TelegramConnectionId = connectionId,
            Name = dto.Name.Trim(),
            SqlText = dto.SqlText.Trim(),
            ScheduleType = dto.ScheduleType,
            IntervalMinutes = dto.IntervalMinutes,
            TimeOfDayMinutes = dto.TimeOfDayMinutes,
            DayOfWeek = dto.DayOfWeek,
            Timezone = timezone,
            IsEnabled = dto.IsEnabled,
            DedupEnabled = dto.DedupEnabled,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        subscription.NextRunAtUtc = subscription.IsEnabled
            ? _scheduleCalculator.CalculateNextRunUtc(subscription, now)
            : null;

        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync();

        return ToDto(subscription, null);
    }

    public async Task<SubscriptionSafeResDto> CreateFromMessageAsync(
        long projectId,
        Guid userId,
        CreateSubscriptionFromMessageReqDto dto)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        if (!Guid.TryParse(dto.MessageId, out var messageId))
            throw new CustomException(ErrorCode.CustomText, "Invalid message id");

        var message = await _db.Messages
                          .AsNoTracking()
                          .Include(m => m.Chat)
                          .Include(m => m.Steps)
                          .FirstOrDefaultAsync(m => m.Id == messageId)
                      ?? throw new CustomException(ErrorCode.CustomText, "Message not found");

        if (message.Chat is null)
            throw new CustomException(ErrorCode.CustomText, "Message chat not found");

        if (message.Chat.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        await EnsureChatAccessAsync(message.Chat, userId);

        var sqlText = GetSqlFromMessage(message);
        ValidateSql(sqlText);

        var databaseId = ResolveDatabaseId(message.Chat, dto.DatabaseId);
        var database = await _db.Databases.AsNoTracking()
                           .FirstOrDefaultAsync(d => d.Id == databaseId)
                       ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        if (database.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        var connectionId = _hash.Decode(dto.TelegramConnectionId);
        var connection = await _db.TelegramConnections.AsNoTracking()
                            .FirstOrDefaultAsync(c => c.Id == connectionId)
                         ?? throw new CustomException(ErrorCode.TelegramConnectionNotFound);

        if (connection.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        if (!connection.IsConnected)
            throw new CustomException(ErrorCode.TelegramConnectionNotConnected);

        await EnsureIntegrationConnectionScopeAsync(connection, projectId);

        var normalizedTimezone = NormalizeTimezone(dto.Timezone);
        ValidateSchedule(dto.ScheduleType, dto.IntervalMinutes, dto.TimeOfDayMinutes, dto.DayOfWeek, normalizedTimezone);

        var name = ResolveSubscriptionName(dto.Name, message, message.Chat);
        ValidateName(name);

        var now = DateTime.UtcNow;
        var subscription = new Subscription
        {
            ProjectId = projectId,
            CreatedByUserId = userId,
            DatabaseId = databaseId,
            TelegramConnectionId = connectionId,
            Name = name.Trim(),
            SqlText = sqlText.Trim(),
            ScheduleType = dto.ScheduleType,
            IntervalMinutes = dto.IntervalMinutes,
            TimeOfDayMinutes = dto.TimeOfDayMinutes,
            DayOfWeek = dto.DayOfWeek,
            Timezone = normalizedTimezone,
            IsEnabled = dto.IsEnabled ?? true,
            DedupEnabled = dto.DedupEnabled ?? true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        subscription.NextRunAtUtc = subscription.IsEnabled
            ? _scheduleCalculator.CalculateNextRunUtc(subscription, now)
            : null;

        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync();

        return ToSafeDto(subscription, null);
    }

    public async Task<SubscriptionResDto> UpdateAsync(long projectId, long id, Guid userId, UpdateSubscriptionReqDto dto)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        ValidateName(dto.Name);
        ValidateSql(dto.SqlText);

        var timezone = NormalizeTimezone(dto.Timezone);
        ValidateSchedule(dto.ScheduleType, dto.IntervalMinutes, dto.TimeOfDayMinutes, dto.DayOfWeek, timezone);

        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(s => s.Id == id && s.ProjectId == projectId)
                           ?? throw new CustomException(ErrorCode.SubscriptionNotFound);

        var databaseId = _hash.Decode(dto.DatabaseId);
        var database = await _db.Databases.AsNoTracking().FirstOrDefaultAsync(d => d.Id == databaseId)
                       ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        if (database.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        var connectionId = _hash.Decode(dto.TelegramConnectionId);
        var connection = await _db.TelegramConnections.AsNoTracking()
                            .FirstOrDefaultAsync(c => c.Id == connectionId)
                         ?? throw new CustomException(ErrorCode.TelegramConnectionNotFound);

        if (connection.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        if (!connection.IsConnected)
            throw new CustomException(ErrorCode.TelegramConnectionNotConnected);

        await EnsureIntegrationConnectionScopeAsync(connection, projectId);

        subscription.Name = dto.Name.Trim();
        subscription.SqlText = dto.SqlText.Trim();
        subscription.DatabaseId = databaseId;
        subscription.TelegramConnectionId = connectionId;
        subscription.ScheduleType = dto.ScheduleType;
        subscription.IntervalMinutes = dto.IntervalMinutes;
        subscription.TimeOfDayMinutes = dto.TimeOfDayMinutes;
        subscription.DayOfWeek = dto.DayOfWeek;
        subscription.Timezone = timezone;
        subscription.IsEnabled = dto.IsEnabled;
        subscription.DedupEnabled = dto.DedupEnabled;
        subscription.UpdatedAtUtc = DateTime.UtcNow;
        subscription.NextRunAtUtc = subscription.IsEnabled
            ? _scheduleCalculator.CalculateNextRunUtc(subscription, subscription.UpdatedAtUtc)
            : null;

        await _db.SaveChangesAsync();
        return ToDto(subscription, null);
    }

    public async Task EnableAsync(long projectId, long id, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(s => s.Id == id && s.ProjectId == projectId)
                           ?? throw new CustomException(ErrorCode.SubscriptionNotFound);

        if (!subscription.IsEnabled)
        {
            subscription.IsEnabled = true;
            subscription.UpdatedAtUtc = DateTime.UtcNow;
            subscription.NextRunAtUtc = _scheduleCalculator.CalculateNextRunUtc(subscription, subscription.UpdatedAtUtc);
            await _db.SaveChangesAsync();
        }
    }

    public async Task DisableAsync(long projectId, long id, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(s => s.Id == id && s.ProjectId == projectId)
                           ?? throw new CustomException(ErrorCode.SubscriptionNotFound);

        if (subscription.IsEnabled)
        {
            subscription.IsEnabled = false;
            subscription.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }
    }

    public async Task DeleteAsync(long projectId, long id, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(s => s.Id == id && s.ProjectId == projectId)
                           ?? throw new CustomException(ErrorCode.SubscriptionNotFound);

        _db.Subscriptions.Remove(subscription);
        await _db.SaveChangesAsync();
    }

    public async Task<SubscriptionRunResDto> RunNowAsync(long projectId, long id, Guid userId, bool isTest = false)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var subscription = await _db.Subscriptions
            .Include(s => s.Database)
            .FirstOrDefaultAsync(s => s.Id == id && s.ProjectId == projectId)
            ?? throw new CustomException(ErrorCode.SubscriptionNotFound);

        var run = await _runner.RunAsync(subscription, isTest, CancellationToken.None);

        if (!isTest)
        {
            subscription.NextRunAtUtc = subscription.IsEnabled
                ? _scheduleCalculator.CalculateNextRunUtc(subscription, DateTime.UtcNow)
                : null;
            subscription.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        return ToRunDto(run, subscription.Id);
    }

    public async Task<PagedResult<SubscriptionRunResDto>> GetRunsAsync(
        long projectId,
        long id,
        Guid userId,
        int page,
        int limit)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var subscription = await _db.Subscriptions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id && s.ProjectId == projectId)
            ?? throw new CustomException(ErrorCode.SubscriptionNotFound);

        var normalizedPage = page <= 0 ? 1 : page;
        var normalizedLimit = limit <= 0 ? 50 : Math.Min(limit, 200);

        var query = _db.SubscriptionRuns
            .AsNoTracking()
            .Where(r => r.SubscriptionId == subscription.Id)
            .OrderByDescending(r => r.StartedAtUtc);

        var total = await query.CountAsync();
        var runs = await query
            .Skip((normalizedPage - 1) * normalizedLimit)
            .Take(normalizedLimit)
            .ToListAsync();

        return new PagedResult<SubscriptionRunResDto>
        {
            Items = runs.Select(r => ToRunDto(r, subscription.Id)).ToList(),
            Total = total,
            Page = normalizedPage,
            Limit = normalizedLimit
        };
    }

    private SubscriptionResDto ToDto(Subscription subscription, SubscriptionRun? lastRun)
    {
        return new SubscriptionResDto
        {
            Id = _hash.Encode(subscription.Id),
            ProjectId = _hash.Encode(subscription.ProjectId),
            DatabaseId = _hash.Encode(subscription.DatabaseId),
            TelegramConnectionId = _hash.Encode(subscription.TelegramConnectionId),
            Name = subscription.Name,
            SqlText = subscription.SqlText,
            ScheduleType = subscription.ScheduleType,
            IntervalMinutes = subscription.IntervalMinutes,
            TimeOfDayMinutes = subscription.TimeOfDayMinutes,
            DayOfWeek = subscription.DayOfWeek,
            Timezone = subscription.Timezone,
            IsEnabled = subscription.IsEnabled,
            DedupEnabled = subscription.DedupEnabled,
            LastRunAtUtc = subscription.LastRunAtUtc,
            NextRunAtUtc = subscription.NextRunAtUtc,
            LastRunStatus = lastRun?.Status,
            LastRunRows = lastRun?.Rows,
            LastRunError = lastRun?.Error,
            CreatedAtUtc = subscription.CreatedAtUtc,
            UpdatedAtUtc = subscription.UpdatedAtUtc
        };
    }

    private SubscriptionSafeResDto ToSafeDto(Subscription subscription, SubscriptionRun? lastRun)
    {
        return new SubscriptionSafeResDto
        {
            Id = _hash.Encode(subscription.Id),
            ProjectId = _hash.Encode(subscription.ProjectId),
            DatabaseId = _hash.Encode(subscription.DatabaseId),
            TelegramConnectionId = _hash.Encode(subscription.TelegramConnectionId),
            Name = subscription.Name,
            ScheduleType = subscription.ScheduleType,
            IntervalMinutes = subscription.IntervalMinutes,
            TimeOfDayMinutes = subscription.TimeOfDayMinutes,
            DayOfWeek = subscription.DayOfWeek,
            Timezone = subscription.Timezone,
            IsEnabled = subscription.IsEnabled,
            DedupEnabled = subscription.DedupEnabled,
            LastRunAtUtc = subscription.LastRunAtUtc,
            NextRunAtUtc = subscription.NextRunAtUtc,
            LastRunStatus = lastRun?.Status,
            LastRunRows = lastRun?.Rows,
            LastRunError = lastRun?.Error,
            CreatedAtUtc = subscription.CreatedAtUtc,
            UpdatedAtUtc = subscription.UpdatedAtUtc
        };
    }

    private SubscriptionRunResDto ToRunDto(SubscriptionRun run, long subscriptionId)
    {
        return new SubscriptionRunResDto
        {
            Id = run.Id,
            SubscriptionId = _hash.Encode(subscriptionId),
            StartedAtUtc = run.StartedAtUtc,
            FinishedAtUtc = run.FinishedAtUtc,
            Status = run.Status,
            Rows = run.Rows,
            ResultHash = run.ResultHash,
            Error = run.Error,
            SentAs = run.SentAs
        };
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new CustomException(ErrorCode.CustomText, "Название подписки обязательно");

        if (name.Length > NameMaxLength)
            throw new CustomException(ErrorCode.CustomText, $"Название превышает {NameMaxLength} символов");
    }

    private static void ValidateSql(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
            throw new CustomException(ErrorCode.InvalidSql, "SQL пустой");

        var trimmed = sql.Trim();
        if (!SelectOnly.IsMatch(trimmed))
            throw new CustomException(ErrorCode.InvalidSql, "Только SELECT разрешён");

        if (trimmed.Contains(';'))
            throw new CustomException(ErrorCode.InvalidSql, "Несколько выражений запрещено");

        if (Forbidden.IsMatch(trimmed))
            throw new CustomException(ErrorCode.InvalidSql, "Запрещённый оператор в SQL");

        if (!LimitRegex.IsMatch(trimmed))
        {
            _ = EnsureLimit(trimmed);
        }
    }

    private static string EnsureLimit(string sql)
    {
        if (LimitRegex.IsMatch(sql))
            return sql;

        return $"{sql.TrimEnd()}\nLIMIT {SqlLimit}";
    }

    private static void ValidateSchedule(
        SubscriptionScheduleType scheduleType,
        int? intervalMinutes,
        int? timeOfDayMinutes,
        int? dayOfWeek,
        string timezone)
    {
        if (string.IsNullOrWhiteSpace(timezone))
            throw new CustomException(ErrorCode.CustomText, "Часовой пояс обязателен");

        if (timezone.Length > MaxTimezoneLength)
            throw new CustomException(ErrorCode.CustomText, $"Часовой пояс превышает {MaxTimezoneLength} символов");

        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        }
        catch (TimeZoneNotFoundException)
        {
            throw new CustomException(ErrorCode.CustomText, "Некорректный часовой пояс");
        }
        catch (InvalidTimeZoneException)
        {
            throw new CustomException(ErrorCode.CustomText, "Некорректный часовой пояс");
        }

        switch (scheduleType)
        {
            case SubscriptionScheduleType.IntervalMinutes:
                if (intervalMinutes is null or < MinIntervalMinutes or > MaxIntervalMinutes)
                    throw new CustomException(ErrorCode.CustomText, "Интервал должен быть от 5 до 1440 минут");
                break;
            case SubscriptionScheduleType.DailyAt:
                if (timeOfDayMinutes is null or < 0 or > 1439)
                    throw new CustomException(ErrorCode.CustomText, "Время дня должно быть от 0 до 1439 минут");
                break;
            case SubscriptionScheduleType.WeeklyAt:
                if (timeOfDayMinutes is null or < 0 or > 1439)
                    throw new CustomException(ErrorCode.CustomText, "Время дня должно быть от 0 до 1439 минут");
                if (dayOfWeek is null or < 0 or > 6)
                    throw new CustomException(ErrorCode.CustomText, "День недели должен быть от 0 до 6");
                break;
            default:
                throw new CustomException(ErrorCode.CustomText, "Неизвестный тип расписания");
        }
    }

    private static string NormalizeTimezone(string? timezone)
    {
        if (string.IsNullOrWhiteSpace(timezone))
            return DefaultTimezone;

        return timezone.Trim();
    }

    private static string ResolveSubscriptionName(string? name, Message message, Chat chat)
    {
        if (!string.IsNullOrWhiteSpace(name))
            return name;

        var baseName = $"Subscription from {chat.Name} {message.CreatedAt:yyyy-MM-dd HH:mm}";
        return baseName.Length <= NameMaxLength
            ? baseName
            : baseName[..NameMaxLength];
    }

    private long ResolveDatabaseId(Chat chat, string? databaseId)
    {
        if (chat.DatabaseId.HasValue)
            return chat.DatabaseId.Value;

        if (string.IsNullOrWhiteSpace(databaseId))
            throw new CustomException(ErrorCode.CustomText, "DatabaseId is required");

        return _hash.Decode(databaseId);
    }

    private static string GetSqlFromMessage(Message message)
    {
        var step = message.Steps
            .Where(s => string.Equals(s.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
            .Where(s => !string.IsNullOrWhiteSpace(s.ArgsJson))
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefault();

        if (step?.ArgsJson is null)
            throw new CustomException(ErrorCode.MessageHasNoSql, "Message has no SQL");

        using var doc = JsonDocument.Parse(step.ArgsJson);
        if (!doc.RootElement.TryGetProperty("sql", out var sqlEl))
            throw new CustomException(ErrorCode.MessageHasNoSql, "Message has no SQL");

        var sql = sqlEl.GetString();
        if (string.IsNullOrWhiteSpace(sql))
            throw new CustomException(ErrorCode.MessageHasNoSql, "Message has no SQL");

        return sql;
    }

    private async Task EnsureChatAccessAsync(Chat chat, Guid userId)
    {
        if (chat.AccessType == ChatAccessType.Private && chat.OwnerId != userId)
            throw new CustomException(ErrorCode.Forbidden);

        if (chat.AccessType == ChatAccessType.Shared)
        {
            var hasAccess = await _db.SharedChatAccesses
                .AnyAsync(x => x.ChatId == chat.Id && x.UserId == userId);

            if (!hasAccess && chat.OwnerId != userId)
                throw new CustomException(ErrorCode.Forbidden);
        }
    }

    private async Task EnsureIntegrationConnectionScopeAsync(TelegramConnection connection, long projectId)
    {
        if (!connection.IntegrationConnectionId.HasValue)
            return;

        var exists = await _db.IntegrationConnections
            .AsNoTracking()
            .AnyAsync(c => c.Id == connection.IntegrationConnectionId.Value && c.ProjectId == projectId);

        if (!exists)
            throw new CustomException(ErrorCode.Forbidden);
    }
}

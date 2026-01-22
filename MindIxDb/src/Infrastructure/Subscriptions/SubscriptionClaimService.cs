using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using mindixdb.Infrastructure.DbContexts;
using Npgsql;

namespace mindixdb.Infrastructure.Subscriptions;

public class SubscriptionClaimService : ISubscriptionClaimService
{
    private readonly AppDbContext _db;

    public SubscriptionClaimService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<List<Subscription>> ClaimDueAsync(
        DateTime nowUtc,
        int limit,
        string instanceId,
        TimeSpan lockDuration,
        CancellationToken cancellationToken)
    {
        if (_db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
        {
            return await ClaimWithPostgresAsync(nowUtc, limit, instanceId, lockDuration, cancellationToken);
        }

        // Fallback for non-PostgreSQL databases with serializable isolation to prevent race conditions
        await using var transaction = await _db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable,
            cancellationToken);

        try
        {
            var due = await _db.Subscriptions
                .Where(s => s.IsEnabled
                            && s.NextRunAtUtc <= nowUtc
                            && (s.LockedUntilUtc == null || s.LockedUntilUtc < nowUtc))
                .OrderBy(s => s.NextRunAtUtc)
                .Take(limit)
                .ToListAsync(cancellationToken);

            var lockedUntil = nowUtc.Add(lockDuration);
            foreach (var subscription in due)
            {
                subscription.LockedUntilUtc = lockedUntil;
                subscription.LockedBy = instanceId;
            }

            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return due;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task<List<Subscription>> ClaimWithPostgresAsync(
        DateTime nowUtc,
        int limit,
        string instanceId,
        TimeSpan lockDuration,
        CancellationToken cancellationToken)
    {
        var results = new List<Subscription>();
        var connection = _db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        var lockedUntil = nowUtc.Add(lockDuration);
        await using var command = connection.CreateCommand();
        command.CommandText = @"
UPDATE ""Subscriptions""
SET ""LockedUntilUtc"" = @lockedUntil,
    ""LockedBy"" = @lockedBy
WHERE ""Id"" IN (
    SELECT ""Id"" FROM ""Subscriptions""
    WHERE ""IsEnabled"" = TRUE
      AND ""NextRunAtUtc"" <= @nowUtc
      AND (""LockedUntilUtc"" IS NULL OR ""LockedUntilUtc"" < @nowUtc)
    ORDER BY ""NextRunAtUtc""
    LIMIT @limit
    FOR UPDATE SKIP LOCKED
)
RETURNING ""Id"", ""ProjectId"", ""CreatedByUserId"", ""DatabaseId"", ""TelegramConnectionId"", ""Name"", ""SqlText"",
          ""ScheduleType"", ""IntervalMinutes"", ""TimeOfDayMinutes"", ""DayOfWeek"", ""Timezone"", ""IsEnabled"", ""DedupEnabled"",
          ""LastRunAtUtc"", ""NextRunAtUtc"", ""LastResultHash"", ""LockedUntilUtc"", ""LockedBy"", ""CreatedAtUtc"", ""UpdatedAtUtc"";";

        var nowParam = new NpgsqlParameter("nowUtc", nowUtc);
        var limitParam = new NpgsqlParameter("limit", limit);
        var lockParam = new NpgsqlParameter("lockedUntil", lockedUntil);
        var byParam = new NpgsqlParameter("lockedBy", instanceId);
        command.Parameters.Add(nowParam);
        command.Parameters.Add(limitParam);
        command.Parameters.Add(lockParam);
        command.Parameters.Add(byParam);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(MapSubscription(reader));
        }

        return results;
    }

    private static Subscription MapSubscription(IDataRecord record)
    {
        return new Subscription
        {
            Id = record.GetInt64(record.GetOrdinal("Id")),
            ProjectId = record.GetInt64(record.GetOrdinal("ProjectId")),
            CreatedByUserId = record.GetGuid(record.GetOrdinal("CreatedByUserId")),
            DatabaseId = record.GetInt64(record.GetOrdinal("DatabaseId")),
            TelegramConnectionId = record.GetInt64(record.GetOrdinal("TelegramConnectionId")),
            Name = record.GetString(record.GetOrdinal("Name")),
            SqlText = record.GetString(record.GetOrdinal("SqlText")),
            ScheduleType = (SubscriptionScheduleType)record.GetInt32(record.GetOrdinal("ScheduleType")),
            IntervalMinutes = record.IsDBNull(record.GetOrdinal("IntervalMinutes"))
                ? null
                : record.GetInt32(record.GetOrdinal("IntervalMinutes")),
            TimeOfDayMinutes = record.IsDBNull(record.GetOrdinal("TimeOfDayMinutes"))
                ? null
                : record.GetInt32(record.GetOrdinal("TimeOfDayMinutes")),
            DayOfWeek = record.IsDBNull(record.GetOrdinal("DayOfWeek"))
                ? null
                : record.GetInt32(record.GetOrdinal("DayOfWeek")),
            Timezone = record.GetString(record.GetOrdinal("Timezone")),
            IsEnabled = record.GetBoolean(record.GetOrdinal("IsEnabled")),
            DedupEnabled = record.GetBoolean(record.GetOrdinal("DedupEnabled")),
            LastRunAtUtc = record.IsDBNull(record.GetOrdinal("LastRunAtUtc"))
                ? null
                : record.GetDateTime(record.GetOrdinal("LastRunAtUtc")),
            NextRunAtUtc = record.IsDBNull(record.GetOrdinal("NextRunAtUtc"))
                ? null
                : record.GetDateTime(record.GetOrdinal("NextRunAtUtc")),
            LastResultHash = record.IsDBNull(record.GetOrdinal("LastResultHash"))
                ? null
                : record.GetString(record.GetOrdinal("LastResultHash")),
            LockedUntilUtc = record.IsDBNull(record.GetOrdinal("LockedUntilUtc"))
                ? null
                : record.GetDateTime(record.GetOrdinal("LockedUntilUtc")),
            LockedBy = record.IsDBNull(record.GetOrdinal("LockedBy"))
                ? null
                : record.GetString(record.GetOrdinal("LockedBy")),
            CreatedAtUtc = record.GetDateTime(record.GetOrdinal("CreatedAtUtc")),
            UpdatedAtUtc = record.GetDateTime(record.GetOrdinal("UpdatedAtUtc"))
        };
    }
}

using Microsoft.Extensions.DependencyInjection;
using MindIxDb.Shared.Errors;
using mindixdb.Infrastructure.DbContexts;
using Xunit;

public class SubscriptionTests
{
    [Fact]
    public async Task CreateAsync_RejectsInvalidSql()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 1,
            UserId = userId,
            Role = UserRole.Admin
        });

        db.Databases.Add(new Database
        {
            Id = 10,
            ProjectId = 1,
            Name = "Main",
            Type = DatabaseType.PostgreSql,
            Host = "localhost",
            Port = 5432,
            Username = "user",
            PasswordEncrypted = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("pass")),
            DatabaseName = "db",
            CreatedById = userId,
            CreatedAt = DateTime.UtcNow
        });

        db.TelegramConnections.Add(new TelegramConnection
        {
            Id = 20,
            ProjectId = 1,
            Name = "Alerts",
            BotToken = "token",
            ChatId = "chat",
            IsConnected = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var hash = new HashIdEncoder();
        var guard = new AccessGuard(db);
        var runner = new FakeSubscriptionRunner();
        var schedule = new SubscriptionScheduleCalculator();
        var service = new SubscriptionService(db, guard, hash, runner, schedule);

        var dto = new CreateSubscriptionReqDto
        {
            Name = "Bad",
            SqlText = "DELETE FROM users",
            DatabaseId = hash.Encode(10),
            TelegramConnectionId = hash.Encode(20),
            ScheduleType = SubscriptionScheduleType.IntervalMinutes,
            IntervalMinutes = 10,
            Timezone = "UTC"
        };

        await Assert.ThrowsAsync<CustomException>(() => service.CreateAsync(1, userId, dto));

        dto.SqlText = "SELECT 1; DROP TABLE users";
        await Assert.ThrowsAsync<CustomException>(() => service.CreateAsync(1, userId, dto));
    }

    [Fact]
    public void CalculateNextRunUtc_HandlesIntervalDailyWeekly()
    {
        var calculator = new SubscriptionScheduleCalculator();
        var now = new DateTime(2025, 1, 1, 10, 0, 0, DateTimeKind.Utc);

        var interval = new Subscription
        {
            ScheduleType = SubscriptionScheduleType.IntervalMinutes,
            IntervalMinutes = 30,
            Timezone = "UTC"
        };
        Assert.Equal(now.AddMinutes(30), calculator.CalculateNextRunUtc(interval, now));

        var daily = new Subscription
        {
            ScheduleType = SubscriptionScheduleType.DailyAt,
            TimeOfDayMinutes = 11 * 60 + 30,
            Timezone = "UTC"
        };
        Assert.Equal(new DateTime(2025, 1, 1, 11, 30, 0, DateTimeKind.Utc), calculator.CalculateNextRunUtc(daily, now));

        var weekly = new Subscription
        {
            ScheduleType = SubscriptionScheduleType.WeeklyAt,
            TimeOfDayMinutes = 9 * 60,
            DayOfWeek = 5,
            Timezone = "UTC"
        };
        Assert.Equal(new DateTime(2025, 1, 3, 9, 0, 0, DateTimeKind.Utc), calculator.CalculateNextRunUtc(weekly, now));
    }

    [Fact]
    public async Task ClaimDueAsync_LocksSubscriptions()
    {
        await using var db = TestDbFactory.CreateContext();
        var claim = new SubscriptionClaimService(db);
        var now = DateTime.UtcNow;

        db.Subscriptions.AddRange(
            new Subscription
            {
                ProjectId = 1,
                CreatedByUserId = Guid.NewGuid(),
                DatabaseId = 1,
                TelegramConnectionId = 1,
                Name = "A",
                SqlText = "SELECT 1",
                ScheduleType = SubscriptionScheduleType.IntervalMinutes,
                IntervalMinutes = 10,
                Timezone = "UTC",
                IsEnabled = true,
                DedupEnabled = true,
                NextRunAtUtc = now.AddMinutes(-1),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new Subscription
            {
                ProjectId = 1,
                CreatedByUserId = Guid.NewGuid(),
                DatabaseId = 1,
                TelegramConnectionId = 1,
                Name = "B",
                SqlText = "SELECT 1",
                ScheduleType = SubscriptionScheduleType.IntervalMinutes,
                IntervalMinutes = 10,
                Timezone = "UTC",
                IsEnabled = true,
                DedupEnabled = true,
                NextRunAtUtc = now.AddMinutes(-1),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

        await db.SaveChangesAsync();

        var first = await claim.ClaimDueAsync(now, 1, "i1", TimeSpan.FromMinutes(2), CancellationToken.None);
        var second = await claim.ClaimDueAsync(now, 1, "i1", TimeSpan.FromMinutes(2), CancellationToken.None);

        Assert.Single(first);
        Assert.Single(second);
        Assert.NotEqual(first[0].Id, second[0].Id);
    }

    [Fact]
    public async Task Runner_DeduplicatesRepeatedResults()
    {
        await using var db = TestDbFactory.CreateContext();
        var sender = new FakeTelegramSender();
        var executor = new FakeSubscriptionQueryExecutor();
        var runner = new SubscriptionRunner(db, executor, sender, new CsvExporter());

        var database = new Database
        {
            Id = 1,
            ProjectId = 1,
            Name = "Main",
            Type = DatabaseType.PostgreSql,
            Host = "localhost",
            Port = 5432,
            Username = "user",
            PasswordEncrypted = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("pass")),
            DatabaseName = "db",
            CreatedById = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow
        };

        db.Databases.Add(database);

        var subscription = new Subscription
        {
            ProjectId = 1,
            CreatedByUserId = Guid.NewGuid(),
            DatabaseId = 1,
            TelegramConnectionId = 2,
            Name = "Report",
            SqlText = "SELECT 1",
            ScheduleType = SubscriptionScheduleType.IntervalMinutes,
            IntervalMinutes = 10,
            Timezone = "UTC",
            IsEnabled = true,
            DedupEnabled = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();

        var first = await runner.RunAsync(subscription, false, CancellationToken.None);
        var second = await runner.RunAsync(subscription, false, CancellationToken.None);

        Assert.Equal(SubscriptionRunStatus.Success, first.Status);
        Assert.Equal(SubscriptionRunStatus.DedupSkipped, second.Status);
        Assert.Equal(1, sender.MessageCount + sender.FileCount);
    }

    [Fact]
    public async Task Runner_TestRun_IgnoresDedup()
    {
        await using var db = TestDbFactory.CreateContext();
        var sender = new FakeTelegramSender();
        var executor = new FakeSubscriptionQueryExecutor();
        var runner = new SubscriptionRunner(db, executor, sender, new CsvExporter());

        var database = new Database
        {
            Id = 2,
            ProjectId = 1,
            Name = "Main",
            Type = DatabaseType.PostgreSql,
            Host = "localhost",
            Port = 5432,
            Username = "user",
            PasswordEncrypted = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("pass")),
            DatabaseName = "db",
            CreatedById = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow
        };

        db.Databases.Add(database);

        var subscription = new Subscription
        {
            ProjectId = 1,
            CreatedByUserId = Guid.NewGuid(),
            DatabaseId = 2,
            TelegramConnectionId = 3,
            Name = "Report",
            SqlText = "SELECT 1",
            ScheduleType = SubscriptionScheduleType.IntervalMinutes,
            IntervalMinutes = 10,
            Timezone = "UTC",
            IsEnabled = true,
            DedupEnabled = true,
            LastResultHash = "SAME",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();

        var result = await runner.RunAsync(subscription, true, CancellationToken.None);

        Assert.Equal(SubscriptionRunStatus.Success, result.Status);
        Assert.Equal(1, sender.MessageCount + sender.FileCount);
    }

    [Fact]
    public async Task Runner_WhenCustomExceptionThrown_StoresFormattedError()
    {
        await using var db = TestDbFactory.CreateContext();
        var sender = new ThrowingTelegramSender();
        var executor = new FakeSubscriptionQueryExecutor();
        var runner = new SubscriptionRunner(db, executor, sender, new CsvExporter());

        var database = new Database
        {
            Id = 3,
            ProjectId = 1,
            Name = "Main",
            Type = DatabaseType.PostgreSql,
            Host = "localhost",
            Port = 5432,
            Username = "user",
            PasswordEncrypted = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("pass")),
            DatabaseName = "db",
            CreatedById = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow
        };

        db.Databases.Add(database);

        var subscription = new Subscription
        {
            ProjectId = 1,
            CreatedByUserId = Guid.NewGuid(),
            DatabaseId = 3,
            TelegramConnectionId = 4,
            Name = "Report",
            SqlText = "SELECT 1",
            ScheduleType = SubscriptionScheduleType.IntervalMinutes,
            IntervalMinutes = 10,
            Timezone = "UTC",
            IsEnabled = true,
            DedupEnabled = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();

        var result = await runner.RunAsync(subscription, false, CancellationToken.None);

        Assert.Equal(SubscriptionRunStatus.Failed, result.Status);
        Assert.Equal("130:TelegramSendFailed - blocked; 125:TelegramConnectionNotConnected - not connected", result.Error);
    }

    private class FakeSubscriptionRunner : ISubscriptionRunner
    {
        public Task<SubscriptionRun> RunAsync(Subscription subscription, bool isTest, CancellationToken cancellationToken)
        {
            return Task.FromResult(new SubscriptionRun
            {
                SubscriptionId = subscription.Id,
                StartedAtUtc = DateTime.UtcNow,
                Status = SubscriptionRunStatus.Success,
                CreatedAtUtc = DateTime.UtcNow
            });
        }
    }

    private class FakeSubscriptionQueryExecutor : ISubscriptionQueryExecutor
    {
        public Task<string> ExecuteAsync(Database database, string sql, CancellationToken cancellationToken)
        {
            var json = "{\"columns\":[{\"name\":\"id\",\"type\":\"int\"}],\"rows\":[[1],[2]],\"rowCount\":2,\"truncated\":false}";
            return Task.FromResult(json);
        }
    }

    private class FakeTelegramSender : ITelegramSender
    {
        public int MessageCount { get; private set; }
        public int FileCount { get; private set; }

        public Task SendMessageAsync(long telegramConnectionId, string message, CancellationToken cancellationToken)
        {
            MessageCount++;
            return Task.CompletedTask;
        }

        public Task SendFileAsync(long telegramConnectionId, string fileName, byte[] content, string caption, CancellationToken cancellationToken)
        {
            FileCount++;
            return Task.CompletedTask;
        }
    }

    private class ThrowingTelegramSender : ITelegramSender
    {
        public Task SendMessageAsync(long telegramConnectionId, string message, CancellationToken cancellationToken)
        {
            throw new CustomException(new List<CustomError>
            {
                new(ErrorCode.TelegramSendFailed, "blocked"),
                new(ErrorCode.TelegramConnectionNotConnected, "not connected")
            });
        }

        public Task SendFileAsync(long telegramConnectionId, string fileName, byte[] content, string caption, CancellationToken cancellationToken)
        {
            return SendMessageAsync(telegramConnectionId, caption, cancellationToken);
        }
    }
}

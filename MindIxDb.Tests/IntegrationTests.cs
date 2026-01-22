using Microsoft.Extensions.Configuration;
using MindIxDb.Domain.Entities;
using mindixdb.Infrastructure.DbContexts;
using Xunit;

public class IntegrationTests
{
    [Fact]
    public async Task StartTelegramConnect_CreatesSessionWithCodeAndExpiry()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var projectId = 10L;

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1 });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var result = await service.StartTelegramConnectAsync(projectId, userId);

        Assert.False(string.IsNullOrWhiteSpace(result.Code));
        Assert.InRange(result.Code.Length, 6, 10);
        Assert.True(result.ExpiresAt > DateTime.UtcNow);

        var session = db.IntegrationConnectSessions.Single();
        Assert.Equal(result.Code, session.Code);
        Assert.Equal(IntegrationConnectSessionStatus.Created, session.Status);
    }

    [Fact]
    public async Task Webhook_WithValidCode_CreatesConnectedConnection()
    {
        await using var db = TestDbFactory.CreateContext();
        var handler = CreateWebhookHandler(db, new FakeTelegramProviderClient(), CreateConfiguration());

        var session = new IntegrationConnectSession
        {
            ProjectId = 1,
            CreatedByUserId = Guid.NewGuid(),
            Provider = IntegrationProvider.Telegram,
            Code = "ABC12345",
            ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            Status = IntegrationConnectSessionStatus.Created,
            CreatedAt = DateTime.UtcNow
        };
        db.IntegrationConnectSessions.Add(session);
        await db.SaveChangesAsync();

        var update = new TelegramWebhookUpdateDto
        {
            Message = new TelegramWebhookUpdateDto.TelegramMessageDto
            {
                Text = "/start ABC12345",
                Chat = new TelegramWebhookUpdateDto.TelegramChatDto { Id = 12345 }
            }
        };

        await handler.HandleUpdateAsync(update);

        var connection = db.IntegrationConnections.Single();
        Assert.Equal(IntegrationConnectionStatus.Connected, connection.Status);
        Assert.NotNull(connection.LastTestedAt);
        Assert.Null(connection.LastError);

        var telegramConnection = db.TelegramConnections.Single();
        Assert.True(telegramConnection.IsConnected);
        Assert.Equal("12345", telegramConnection.ChatId);
        Assert.Equal("test_token", telegramConnection.BotToken);
        Assert.Equal(connection.Id, telegramConnection.IntegrationConnectionId);
    }

    [Fact]
    public async Task Webhook_WhenTelegramSendFails_SetsTestFailed()
    {
        await using var db = TestDbFactory.CreateContext();
        var telegram = new FakeTelegramProviderClient
        {
            ExceptionToThrow = new CustomException(ErrorCode.TelegramSendFailed, "blocked")
        };
        var handler = CreateWebhookHandler(db, telegram, CreateConfiguration());

        db.IntegrationConnectSessions.Add(new IntegrationConnectSession
        {
            ProjectId = 1,
            CreatedByUserId = Guid.NewGuid(),
            Provider = IntegrationProvider.Telegram,
            Code = "ZZTOP12",
            ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            Status = IntegrationConnectSessionStatus.Created,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var update = new TelegramWebhookUpdateDto
        {
            Message = new TelegramWebhookUpdateDto.TelegramMessageDto
            {
                Text = "/start ZZTOP12",
                Chat = new TelegramWebhookUpdateDto.TelegramChatDto { Id = 42 }
            }
        };

        await handler.HandleUpdateAsync(update);

        var connection = db.IntegrationConnections.Single();
        Assert.Equal(IntegrationConnectionStatus.TestFailed, connection.Status);
        Assert.Equal("blocked", connection.LastError);
    }

    [Fact]
    public async Task TestEndpoint_UpdatesLastTestedAtAndStatus()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var projectId = 4L;

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1 });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId });
        db.IntegrationConnections.Add(new IntegrationConnection
        {
            ProjectId = projectId,
            CreatedByUserId = userId,
            Provider = IntegrationProvider.Telegram,
            DisplayName = "Telegram",
            Status = IntegrationConnectionStatus.TestFailed,
            IsEnabled = false,
            TargetId = "123",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            UpdatedAt = DateTime.UtcNow.AddMinutes(-5)
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var connection = db.IntegrationConnections.Single();

        var result = await service.TestConnectionAsync(projectId, userId, connection.Id);

        Assert.Equal(IntegrationConnectionStatus.Connected, result.Status);
        Assert.NotNull(result.LastTestedAt);
    }

    [Fact]
    public async Task Disconnect_DisablesLinkedTelegramConnection()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var projectId = 7L;

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1 });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId });
        db.IntegrationConnections.Add(new IntegrationConnection
        {
            ProjectId = projectId,
            CreatedByUserId = userId,
            Provider = IntegrationProvider.Telegram,
            DisplayName = "Telegram",
            Status = IntegrationConnectionStatus.Connected,
            IsEnabled = true,
            TargetId = "999",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            UpdatedAt = DateTime.UtcNow.AddMinutes(-5)
        });
        await db.SaveChangesAsync();

        var config = CreateConfiguration();
        var bridge = new TelegramConnectionBridge(db, config);
        var service = new IntegrationsService(
            db,
            new AccessGuard(db),
            new HashIdEncoder(),
            new FakeTelegramProviderClient(),
            bridge,
            config);

        var integration = db.IntegrationConnections.Single();
        await bridge.SyncFromIntegrationAsync(projectId, integration.Id);

        await service.DisconnectAsync(projectId, userId, integration.Id);

        var telegramConnection = db.TelegramConnections.Single();
        Assert.False(telegramConnection.IsConnected);
    }

    [Fact]
    public async Task CreateSubscription_WithBridgeConnection_Succeeds()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var projectId = 8L;

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1 });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId });
        db.Databases.Add(new Database
        {
            Id = 30,
            ProjectId = projectId,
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
        db.IntegrationConnectSessions.Add(new IntegrationConnectSession
        {
            ProjectId = projectId,
            CreatedByUserId = userId,
            Provider = IntegrationProvider.Telegram,
            Code = "SUB12345",
            ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            Status = IntegrationConnectSessionStatus.Created,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var handler = CreateWebhookHandler(db, new FakeTelegramProviderClient(), CreateConfiguration());
        await handler.HandleUpdateAsync(new TelegramWebhookUpdateDto
        {
            Message = new TelegramWebhookUpdateDto.TelegramMessageDto
            {
                Text = "/start SUB12345",
                Chat = new TelegramWebhookUpdateDto.TelegramChatDto { Id = 555 }
            }
        });

        var telegramConnection = db.TelegramConnections.Single();

        var service = new SubscriptionService(
            db,
            new AccessGuard(db),
            new HashIdEncoder(),
            new FakeSubscriptionRunner(),
            new SubscriptionScheduleCalculator());

        var hash = new HashIdEncoder();
        var result = await service.CreateAsync(projectId, userId, new CreateSubscriptionReqDto
        {
            Name = "Alerts",
            SqlText = "SELECT 1",
            DatabaseId = hash.Encode(30),
            TelegramConnectionId = hash.Encode(telegramConnection.Id),
            ScheduleType = SubscriptionScheduleType.IntervalMinutes,
            IntervalMinutes = 10,
            Timezone = "UTC",
            IsEnabled = true,
            DedupEnabled = false
        });

        Assert.Equal(hash.Encode(telegramConnection.Id), result.TelegramConnectionId);
    }

    private static IntegrationsService CreateService(AppDbContext db)
    {
        var config = CreateConfiguration();

        return new IntegrationsService(
            db,
            new AccessGuard(db),
            new HashIdEncoder(),
            new FakeTelegramProviderClient(),
            new TelegramConnectionBridge(db, config),
            config);
    }

    private static TelegramWebhookHandler CreateWebhookHandler(
        AppDbContext db,
        FakeTelegramProviderClient telegram,
        IConfiguration configuration)
    {
        return new TelegramWebhookHandler(db, telegram, new TelegramConnectionBridge(db, configuration));
    }

    private static IConfiguration CreateConfiguration()
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Integrations:Telegram:BotUsername"] = "test_bot",
                ["Integrations:Telegram:BotToken"] = "test_token"
            })
            .Build();
    }

    private sealed class FakeTelegramProviderClient : ITelegramProviderClient
    {
        public Exception? ExceptionToThrow { get; set; }

        public Task SendTestMessageAsync(string chatId, CancellationToken ct = default)
        {
            return SendMessageAsync(chatId, "test", ct);
        }

        public Task SendMessageAsync(string chatId, string text, CancellationToken ct = default)
        {
            if (ExceptionToThrow != null)
                throw ExceptionToThrow;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSubscriptionRunner : ISubscriptionRunner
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
}

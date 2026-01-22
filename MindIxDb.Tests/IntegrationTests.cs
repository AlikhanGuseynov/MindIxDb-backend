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
        var handler = CreateWebhookHandler(db, new FakeTelegramProviderClient());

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
    }

    [Fact]
    public async Task Webhook_WhenTelegramSendFails_SetsTestFailed()
    {
        await using var db = TestDbFactory.CreateContext();
        var telegram = new FakeTelegramProviderClient
        {
            ExceptionToThrow = new CustomException(ErrorCode.TelegramSendFailed, "blocked")
        };
        var handler = CreateWebhookHandler(db, telegram);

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

    private static IntegrationsService CreateService(AppDbContext db)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Integrations:Telegram:BotUsername"] = "test_bot"
            })
            .Build();

        return new IntegrationsService(
            db,
            new AccessGuard(db),
            new HashIdEncoder(),
            new FakeTelegramProviderClient(),
            config);
    }

    private static TelegramWebhookHandler CreateWebhookHandler(AppDbContext db, FakeTelegramProviderClient telegram)
    {
        return new TelegramWebhookHandler(db, telegram);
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
}

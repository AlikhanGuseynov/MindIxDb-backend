using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using mindixdb.Infrastructure.DbContexts;

public class TelegramConnectionBridge : ITelegramConnectionBridge
{
    private const string DefaultName = "Telegram";

    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;

    public TelegramConnectionBridge(AppDbContext db, IConfiguration configuration)
    {
        _db = db;
        _configuration = configuration;
    }

    public async Task SyncFromIntegrationAsync(long projectId, long integrationConnectionId, CancellationToken ct = default)
    {
        var integration = await _db.IntegrationConnections
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == integrationConnectionId && c.ProjectId == projectId, ct)
            ?? throw new CustomException(ErrorCode.IntegrationConnectionNotFound);

        if (integration.Provider != IntegrationProvider.Telegram)
            throw new CustomException(ErrorCode.CustomText, "Integration is not Telegram.");

        if (string.IsNullOrWhiteSpace(integration.TargetId))
            throw new CustomException(ErrorCode.CustomText, "Telegram chat id is missing.");

        var botToken = _configuration["Integrations:Telegram:BotToken"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(botToken))
            throw new CustomException(ErrorCode.TelegramSendFailed, "Telegram bot token is not configured.");

        var now = DateTime.UtcNow;
        var isConnected = integration.Status == IntegrationConnectionStatus.Connected && integration.IsEnabled;

        var connection = await _db.TelegramConnections
            .FirstOrDefaultAsync(c => c.IntegrationConnectionId == integrationConnectionId, ct);

        if (connection == null)
        {
            connection = await _db.TelegramConnections
                .FirstOrDefaultAsync(c => c.ProjectId == projectId
                                          && c.ChatId == integration.TargetId
                                          && c.IntegrationConnectionId == null,
                    ct);
        }

        if (connection == null)
        {
            connection = new TelegramConnection
            {
                ProjectId = projectId,
                ChatId = integration.TargetId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _db.TelegramConnections.Add(connection);
        }

        connection.ProjectId = projectId;
        connection.ChatId = integration.TargetId;
        connection.BotToken = botToken;
        connection.IsConnected = isConnected;
        connection.IntegrationConnectionId = integrationConnectionId;
        connection.Name = string.IsNullOrWhiteSpace(integration.DisplayName) ? DefaultName : integration.DisplayName;
        connection.UpdatedAtUtc = now;

        await _db.SaveChangesAsync(ct);
    }
}

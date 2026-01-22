using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class TelegramWebhookHandler : ITelegramWebhookHandler
{
    private const string DefaultDisplayName = "Telegram (private chat)";

    private readonly AppDbContext _db;
    private readonly ITelegramProviderClient _telegram;
    private readonly ITelegramConnectionBridge _bridge;

    public TelegramWebhookHandler(
        AppDbContext db,
        ITelegramProviderClient telegram,
        ITelegramConnectionBridge bridge)
    {
        _db = db;
        _telegram = telegram;
        _bridge = bridge;
    }

    public async Task HandleUpdateAsync(TelegramWebhookUpdateDto update, CancellationToken ct = default)
    {
        if (!TryGetStartCode(update, out var code, out var chatId, out var targetMetaJson))
            return;

        var now = DateTime.UtcNow;
        var session = await _db.IntegrationConnectSessions
            .FirstOrDefaultAsync(s => s.Provider == IntegrationProvider.Telegram
                                      && s.Code == code
                                      && s.Status == IntegrationConnectSessionStatus.Created,
                ct);

        if (session == null)
            return;

        if (session.ExpiresAt <= now)
        {
            session.Status = IntegrationConnectSessionStatus.Expired;
            await _db.SaveChangesAsync(ct);
            return;
        }

        var connection = await _db.IntegrationConnections
            .FirstOrDefaultAsync(c => c.ProjectId == session.ProjectId
                                      && c.CreatedByUserId == session.CreatedByUserId
                                      && c.Provider == IntegrationProvider.Telegram
                                      && c.TargetId == chatId,
                ct);

        if (connection == null)
        {
            connection = new IntegrationConnection
            {
                ProjectId = session.ProjectId,
                CreatedByUserId = session.CreatedByUserId,
                Provider = IntegrationProvider.Telegram,
                DisplayName = DefaultDisplayName,
                Status = IntegrationConnectionStatus.PendingTest,
                IsEnabled = true,
                TargetId = chatId,
                TargetMetaJson = targetMetaJson,
                CreatedAt = now,
                UpdatedAt = now
            };
            _db.IntegrationConnections.Add(connection);
        }
        else
        {
            connection.Status = IntegrationConnectionStatus.PendingTest;
            connection.IsEnabled = true;
            connection.UpdatedAt = now;
            connection.TargetMetaJson ??= targetMetaJson;
            if (string.IsNullOrWhiteSpace(connection.DisplayName))
                connection.DisplayName = DefaultDisplayName;
        }

        session.Status = IntegrationConnectSessionStatus.Completed;
        session.CompletedAt = now;
        await _db.SaveChangesAsync(ct);

        try
        {
            await _telegram.SendTestMessageAsync(chatId, ct);
            connection.Status = IntegrationConnectionStatus.Connected;
            connection.LastError = null;
            connection.LastTestedAt = now;
            connection.UpdatedAt = now;
        }
        catch (CustomException ex)
        {
            connection.Status = IntegrationConnectionStatus.TestFailed;
            connection.LastError = ex.Message;
            connection.LastTestedAt = now;
            connection.UpdatedAt = now;
        }

        await _db.SaveChangesAsync(ct);

        await _bridge.SyncFromIntegrationAsync(connection.ProjectId, connection.Id, ct);
    }

    private static bool TryGetStartCode(
        TelegramWebhookUpdateDto update,
        out string code,
        out string chatId,
        out string? targetMetaJson)
    {
        code = string.Empty;
        chatId = string.Empty;
        targetMetaJson = null;

        var message = update.Message;
        if (message?.Chat == null)
            return false;

        var text = message.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !string.Equals(parts[0], "/start", StringComparison.OrdinalIgnoreCase))
            return false;

        code = parts[1].Trim();
        if (string.IsNullOrWhiteSpace(code))
            return false;

        chatId = message.Chat.Id.ToString(CultureInfo.InvariantCulture);
        var meta = new
        {
            username = message.Chat.Username,
            type = message.Chat.Type
        };
        if (!string.IsNullOrWhiteSpace(meta.username) || !string.IsNullOrWhiteSpace(meta.type))
            targetMetaJson = JsonSerializer.Serialize(meta);

        return true;
    }
}

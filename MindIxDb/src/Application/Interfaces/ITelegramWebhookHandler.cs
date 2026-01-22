public interface ITelegramWebhookHandler
{
    Task HandleUpdateAsync(TelegramWebhookUpdateDto update, CancellationToken ct = default);
}

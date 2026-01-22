public interface ITelegramProviderClient
{
    Task SendTestMessageAsync(string chatId, CancellationToken ct = default);
    Task SendMessageAsync(string chatId, string text, CancellationToken ct = default);
}

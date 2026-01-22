public interface ITelegramSender
{
    Task SendMessageAsync(long telegramConnectionId, string message, CancellationToken cancellationToken);
    Task SendFileAsync(long telegramConnectionId, string fileName, byte[] content, string caption, CancellationToken cancellationToken);
}

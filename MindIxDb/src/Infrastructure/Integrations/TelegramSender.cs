using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class TelegramSender : ITelegramSender
{
    private readonly AppDbContext _db;
    private readonly HttpClient _httpClient;

    public TelegramSender(AppDbContext db, HttpClient httpClient)
    {
        _db = db;
        _httpClient = httpClient;
    }

    public async Task SendMessageAsync(long telegramConnectionId, string message, CancellationToken cancellationToken)
    {
        var connection = await GetConnectionAsync(telegramConnectionId, cancellationToken);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["chat_id"] = connection.ChatId,
            ["text"] = message
        });

        var response = await _httpClient.PostAsync(BuildUrl(connection.BotToken, "sendMessage"), content, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task SendFileAsync(
        long telegramConnectionId,
        string fileName,
        byte[] content,
        string caption,
        CancellationToken cancellationToken)
    {
        var connection = await GetConnectionAsync(telegramConnectionId, cancellationToken);

        using var multipart = new MultipartFormDataContent();
        multipart.Add(new StringContent(connection.ChatId), "chat_id");
        multipart.Add(new StringContent(caption), "caption");

        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
        multipart.Add(fileContent, "document", fileName);

        var response = await _httpClient.PostAsync(BuildUrl(connection.BotToken, "sendDocument"), multipart, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task<TelegramConnection> GetConnectionAsync(long telegramConnectionId, CancellationToken cancellationToken)
    {
        var connection = await _db.TelegramConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == telegramConnectionId, cancellationToken)
            ?? throw new CustomException(ErrorCode.TelegramConnectionNotFound);

        if (!connection.IsConnected)
            throw new CustomException(ErrorCode.TelegramConnectionNotConnected);

        return connection;
    }

    private static string BuildUrl(string token, string method)
    {
        return $"https://api.telegram.org/bot{token}/{method}";
    }
}

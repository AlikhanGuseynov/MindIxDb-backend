using System.Net;
using System.Net.Http.Json;

public class TelegramProviderClient : ITelegramProviderClient
{
    private const string TestMessageText = "✅ MindixDB: Telegram connected successfully.";
    private readonly HttpClient _httpClient;
    private readonly string _botToken;

    public TelegramProviderClient(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClient = httpClientFactory.CreateClient();
        _botToken = configuration["Integrations:Telegram:BotToken"] ?? string.Empty;
    }

    public Task SendTestMessageAsync(string chatId, CancellationToken ct = default)
    {
        return SendMessageAsync(chatId, TestMessageText, ct);
    }

    public async Task SendMessageAsync(string chatId, string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_botToken))
            throw new CustomException(ErrorCode.TelegramSendFailed, "Telegram bot token is not configured.");

        var url = $"https://api.telegram.org/bot{_botToken}/sendMessage";
        var payload = new
        {
            chat_id = chatId,
            text
        };

        var response = await _httpClient.PostAsJsonAsync(url, payload, ct);
        if (response.IsSuccessStatusCode)
            return;

        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new CustomException(ErrorCode.TelegramSendFailed, "Telegram bot token is invalid.");

        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new CustomException(ErrorCode.TelegramSendFailed, "Telegram bot was blocked by the user.");

        if (response.StatusCode == HttpStatusCode.BadRequest)
            throw new CustomException(ErrorCode.TelegramSendFailed, "Telegram chat is invalid.");

        var body = await response.Content.ReadAsStringAsync(ct);
        var message = string.IsNullOrWhiteSpace(body) ? "Telegram send failed." : $"Telegram send failed: {body}";
        throw new CustomException(ErrorCode.TelegramSendFailed, message);
    }
}

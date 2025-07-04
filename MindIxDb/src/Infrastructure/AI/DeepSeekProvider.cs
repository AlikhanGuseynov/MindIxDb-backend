using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace mindixdb.Infrastructure.AI;

public class DeepSeekProvider : IAiProvider
{
    private readonly HttpClient _http;
    private readonly string _apiKey;

    public DeepSeekProvider(IConfiguration config, IHttpClientFactory factory)
    {
        _http = factory.CreateClient();
        _apiKey = config["DeepSeek:ApiKey"] ?? throw new Exception("DeepSeek API key not configured");
    }

    public async Task<string> GenerateAnswerAsync(string prompt, string model, CancellationToken cancellationToken = default)
    {
        var endpoint = "https://api.deepseek.com/chat/completions";

        var body = new
        {
            model = model,
            messages = new[]
            {
                new { role = "user", content = prompt }
            }
        };

        var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        var response = await _http.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);

        return doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString()!;
    }
}
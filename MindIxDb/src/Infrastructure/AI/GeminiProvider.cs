using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace mindixdb.Infrastructure.AI;

public class GeminiProvider : IAiProvider
{
    private readonly HttpClient _http;
    private readonly string _apiKey;

    public GeminiProvider(IConfiguration config, IHttpClientFactory factory)
    {
        _http = factory.CreateClient();
        _apiKey = config["Gemini:ApiKey"] ?? throw new Exception("Gemini API key not configured");
    }

    public async Task<string> GenerateAnswerAsync(string prompt, string model, CancellationToken cancellationToken = default)
    {
        var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={_apiKey}";

        var body = new
        {
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = prompt }
                    }
                }
            }
        };

        var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

        var response = await _http.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);

        return doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString()!;
    }
}
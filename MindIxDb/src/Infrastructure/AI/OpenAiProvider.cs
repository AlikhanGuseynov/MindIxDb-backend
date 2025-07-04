using System.Text;
using System.Text.Json;

public class OpenAiProvider : IAiProvider
{
    private readonly HttpClient _http;
    private readonly string _apiKey;

    public OpenAiProvider(IConfiguration config, IHttpClientFactory factory)
    {
        _http = factory.CreateClient();
        _apiKey = config["OpenAI:ApiKey"]!;
    }

    public async Task<string> GenerateAnswerAsync(string prompt, string model, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            model = model, // теперь динамично
            messages = new[]
            {
                new { role = "user", content = prompt }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        var response = await _http.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);

        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!;
    }
}
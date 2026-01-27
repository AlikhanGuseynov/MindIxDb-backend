using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MindIxDb.Infrastructure.Observability;

namespace mindixdb.Infrastructure.AI;

public class GeminiProvider : IAiProvider
{
    private readonly string _apiKey;
    private readonly HttpClient _http;
    private readonly string _model;
    private readonly LangfuseTracing _tracing;

    public GeminiProvider(string model, IConfiguration config, IHttpClientFactory factory, LangfuseTracing tracing)
    {
        _model = model;
        _http = factory.CreateClient();
        _apiKey = config["Gemini:ApiKey"] ?? throw new Exception("Gemini API key not configured");
        _tracing = tracing;
    }

    public async Task<string> GenerateAnswerAsync(string prompt, CancellationToken cancellationToken = default)
    {
        using var activity = _tracing.StartLlmCallActivity();
        activity?.SetTag("llm.provider", "gemini");
        activity?.SetTag("llm.model", _model);
        if (_tracing.EffectiveLogPayloads)
        {
            activity?.SetTag("prompt.text", prompt);
        }
        else
        {
            activity?.SetTag("prompt.hash", _tracing.ComputeSha256(prompt));
        }

        var endpoint =
            $"https://generativelanguage.googleapis.com/v1beta/models/{_model}:generateContent?key={_apiKey}";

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

        var stopwatch = Stopwatch.StartNew();
        var response = await _http.SendAsync(request, cancellationToken);
        stopwatch.Stop();
        activity?.SetTag("llm.latency.ms", stopwatch.ElapsedMilliseconds);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);

        var content = doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString()!;
        if (_tracing.EffectiveLogPayloads)
        {
            activity?.SetTag("output.text", content);
        }
        else
        {
            activity?.SetTag("output.hash", _tracing.ComputeSha256(content));
        }

        if (doc.RootElement.TryGetProperty("usageMetadata", out var usage))
        {
            if (usage.TryGetProperty("promptTokenCount", out var promptTokens))
            {
                activity?.SetTag("llm.tokens.prompt", promptTokens.GetInt32());
            }

            if (usage.TryGetProperty("candidatesTokenCount", out var completionTokens))
            {
                activity?.SetTag("llm.tokens.completion", completionTokens.GetInt32());
            }

            if (usage.TryGetProperty("totalTokenCount", out var totalTokens))
            {
                activity?.SetTag("llm.tokens.total", totalTokens.GetInt32());
            }
        }

        return content;
    }
}

using System.Net.Http.Headers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MindIxDb.Infrastructure.Observability;

namespace mindixdb.Infrastructure.AI;

public class DeepSeekProvider : IAiProvider
{
    private readonly string _apiKey;
    private readonly HttpClient _http;
    private readonly string _model;
    private readonly LangfuseTracing _tracing;

    public DeepSeekProvider(string model, IConfiguration config, IHttpClientFactory factory, LangfuseTracing tracing)
    {
        _model = model;
        _http = factory.CreateClient();
        _apiKey = config["DeepSeek:ApiKey"] ?? throw new Exception("DeepSeek API key not configured");
        _tracing = tracing;
    }

    public async Task<string> GenerateAnswerAsync(string prompt, CancellationToken cancellationToken = default)
    {
        using var activity = _tracing.StartLlmCallActivity();
        activity?.SetTag("llm.provider", "deepseek");
        activity?.SetTag("llm.model", _model);
        if (_tracing.EffectiveLogPayloads)
        {
            activity?.SetTag("prompt.text", prompt);
        }
        else
        {
            activity?.SetTag("prompt.hash", _tracing.ComputeSha256(prompt));
        }

        var endpoint = "https://api.deepseek.com/chat/completions";

        var body = new
        {
            model = _model,
            messages = new[]
            {
                new { role = "user", content = prompt }
            }
        };

        var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        var stopwatch = Stopwatch.StartNew();
        var response = await _http.SendAsync(request, cancellationToken);
        stopwatch.Stop();
        activity?.SetTag("llm.latency.ms", stopwatch.ElapsedMilliseconds);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);

        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString()!;
        if (_tracing.EffectiveLogPayloads)
        {
            activity?.SetTag("output.text", content);
        }
        else
        {
            activity?.SetTag("output.hash", _tracing.ComputeSha256(content));
        }

        if (doc.RootElement.TryGetProperty("usage", out var usage))
        {
            if (usage.TryGetProperty("prompt_tokens", out var promptTokens))
            {
                activity?.SetTag("llm.tokens.prompt", promptTokens.GetInt32());
            }

            if (usage.TryGetProperty("completion_tokens", out var completionTokens))
            {
                activity?.SetTag("llm.tokens.completion", completionTokens.GetInt32());
            }

            if (usage.TryGetProperty("total_tokens", out var totalTokens))
            {
                activity?.SetTag("llm.tokens.total", totalTokens.GetInt32());
            }
        }

        return content;
    }
}

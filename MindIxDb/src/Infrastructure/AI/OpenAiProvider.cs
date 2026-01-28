using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using MindIxDb.Infrastructure.Observability;

public class OpenAiProvider : IAiProvider
{
    private readonly string _apiKey;
    private readonly HttpClient _http;
    private readonly string _model;
    private readonly LangfuseTracing _tracing;

    public OpenAiProvider(string model, IConfiguration config, IHttpClientFactory factory, LangfuseTracing tracing)
    {
        _model = model;
        _http = factory.CreateClient();
        _apiKey = config["OpenAI:ApiKey"] ?? throw new Exception("OpenAI API key not configured");
        _tracing = tracing;
    }

    public async Task<string> GenerateAnswerAsync(string prompt, CancellationToken cancellationToken = default)
    {
        using var activity = _tracing.StartLlmCallActivity();

        // Provider/model tags
        activity?.SetTag("llm.provider", "openai");
        activity?.SetTag("llm.model", _model);

        // INPUT: set BOTH langfuse.* and input.value for compatibility
        if (_tracing.EffectiveLogPayloads)
        {
            activity?.SetTag("langfuse.input", prompt);
            activity?.SetTag("input.value", prompt);
        }
        else
        {
            var h = _tracing.ComputeSha256(prompt);
            activity?.SetTag("langfuse.input", h);
            activity?.SetTag("input.value", h);
        }

        var body = new
        {
            model = _model,
            messages = new[] { new { role = "user", content = prompt } }
        };

        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        var stopwatch = Stopwatch.StartNew();
        var response = await _http.SendAsync(request, cancellationToken);
        stopwatch.Stop();

        activity?.SetTag("llm.latency.ms", stopwatch.ElapsedMilliseconds);

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        using var doc = JsonDocument.Parse(json);

        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        // OUTPUT: set BOTH langfuse.* and output.value for compatibility
        if (_tracing.EffectiveLogPayloads)
        {
            activity?.SetTag("langfuse.output", content);
            activity?.SetTag("output.value", content);
        }
        else
        {
            var h = _tracing.ComputeSha256(content);
            activity?.SetTag("langfuse.output", h);
            activity?.SetTag("output.value", h);
        }

        // Tokens: keep your existing + add gen_ai.* aliases for compatibility
        if (doc.RootElement.TryGetProperty("usage", out var usage))
        {
            if (usage.TryGetProperty("prompt_tokens", out var promptTokensEl))
            {
                var v = promptTokensEl.GetInt32();
                activity?.SetTag("llm.tokens.prompt", v);
                activity?.SetTag("gen_ai.usage.input_tokens", v);
            }

            if (usage.TryGetProperty("completion_tokens", out var completionTokensEl))
            {
                var v = completionTokensEl.GetInt32();
                activity?.SetTag("llm.tokens.completion", v);
                activity?.SetTag("gen_ai.usage.output_tokens", v);
            }

            if (usage.TryGetProperty("total_tokens", out var totalTokensEl))
            {
                var v = totalTokensEl.GetInt32();
                activity?.SetTag("llm.tokens.total", v);
                activity?.SetTag("gen_ai.usage.total_tokens", v);
            }
        }

        return content;
    }
}

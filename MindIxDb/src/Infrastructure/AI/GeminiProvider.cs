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

        // Mark this observation as a generation (important for usage/cost tracking)
        activity?.SetTag("langfuse.observation.type", "generation");
        activity?.SetTag("gen_ai.request.model", _model);
        activity?.SetTag("gen_ai.system", "gemini");

        // Optional (can keep for your own filtering)
        activity?.SetTag("llm.provider", "openai");
        activity?.SetTag("llm.model", _model);

        // INPUT (correct keys)
        if (_tracing.EffectiveLogPayloads)
        {
            var safePrompt = LangfusePayloadRedactor.Redact(prompt);
            activity?.SetTag("langfuse.observation.input", safePrompt);
            activity?.SetTag("input.value", safePrompt); // OpenInference-compatible
        }
        else
        {
            var h = _tracing.ComputeSha256(prompt);
            activity?.SetTag("langfuse.observation.input", h);
            activity?.SetTag("input.value", h);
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

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        using var doc = JsonDocument.Parse(json);

        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        // OUTPUT (correct keys)
        if (_tracing.EffectiveLogPayloads)
        {
            var safeContent = LangfusePayloadRedactor.Redact(content);
            activity?.SetTag("langfuse.observation.output", safeContent);
            activity?.SetTag("output.value", safeContent);
        }
        else
        {
            var h = _tracing.ComputeSha256(content);
            activity?.SetTag("langfuse.observation.output", h);
            activity?.SetTag("output.value", h);
        }

        // TOKENS (GenAI semantic conventions)
        if (doc.RootElement.TryGetProperty("usage", out var usage))
        {
            if (usage.TryGetProperty("prompt_tokens", out var promptTokensEl))
            {
                var v = promptTokensEl.GetInt32();
                activity?.SetTag("gen_ai.usage.input_tokens", v);
            }

            if (usage.TryGetProperty("completion_tokens", out var completionTokensEl))
            {
                var v = completionTokensEl.GetInt32();
                activity?.SetTag("gen_ai.usage.output_tokens", v);
            }

            if (usage.TryGetProperty("total_tokens", out var totalTokensEl))
            {
                var v = totalTokensEl.GetInt32();
                activity?.SetTag("gen_ai.usage.total_tokens", v);
            }
        }

        return content;
    }
}

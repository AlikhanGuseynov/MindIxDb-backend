using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Infrastructure.Observability;

namespace MindIxDb.Infrastructure.AI;

/// <summary>
/// Клиент Chat Completions со стримингом и нативными tool calls.
///
/// Заменяет IAiProvider.GenerateAnswerAsync(string) -> string, который склеивал
/// всю историю в один user-месседж и не умел ни ролей, ни тулов, ни стрима.
///
/// Протокол выбран сознательно: на Chat Completions говорят и OpenAI, и DeepSeek,
/// поэтому смена провайдера остаётся вопросом конфигурации.
///
/// Трансляция протокола вынесена в ChatCompletionsMapper и ToolCallAssembler —
/// здесь остаётся только ввод-вывод.
/// </summary>
public sealed class ChatCompletionsModelClient : IModelClient
{
    private const int MaxRetries = 3;
    private const string DataPrefix = "data: ";
    private const string DoneMarker = "[DONE]";

    private readonly HttpClient _http;
    private readonly LangfuseTracing _tracing;
    private readonly string _endpoint;
    private readonly string _apiKey;
    private readonly string _defaultModel;
    private readonly string _providerName;

    public ChatCompletionsModelClient(
        IConfiguration config,
        IHttpClientFactory httpClientFactory,
        LangfuseTracing tracing,
        IOptions<AgentRuntimeOptions> options)
    {
        _http = httpClientFactory.CreateClient();
        _tracing = tracing;

        var runtime = options.Value;
        _defaultModel = runtime.Model;
        _providerName = (runtime.Provider ?? "openai").Trim().ToLowerInvariant();

        (_endpoint, var keyPath) = _providerName switch
        {
            "deepseek" => ("https://api.deepseek.com/v1/chat/completions", "DeepSeek:ApiKey"),
            "openai" => ("https://api.openai.com/v1/chat/completions", "OpenAI:ApiKey"),
            _ => throw new InvalidOperationException(
                $"Неизвестный AgentRuntime:Provider '{runtime.Provider}'. Ожидается 'openai' или 'deepseek'.")
        };

        _apiKey = config[keyPath]
                  ?? throw new InvalidOperationException($"Не настроен ключ '{keyPath}'.");
    }

    public async IAsyncEnumerable<ModelStreamEvent> StreamAsync(
        ModelRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var activity = _tracing.StartLlmCallActivity();

        var model = string.IsNullOrWhiteSpace(request.Model) ? _defaultModel : request.Model!;

        activity?.SetTag("langfuse.observation.type", "generation");
        activity?.SetTag("gen_ai.request.model", model);
        activity?.SetTag("gen_ai.system", _providerName);
        activity?.SetTag("llm.provider", _providerName);
        activity?.SetTag("llm.model", model);
        activity?.SetTag("codex.tools.count", request.Tools.Count);

        var payload = JsonSerializer.Serialize(BuildRequestBody(request, model, _providerName));
        TagPayload(activity, "input", payload);

        using var response = await SendWithRetryAsync(payload, ct);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(
                $"Запрос к модели не удался ({(int)response.StatusCode}): {Shorten(error, 500)}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var assembler = new ToolCallAssembler();
        var assistantText = new StringBuilder();
        TokenUsage? usage = null;

        while (true)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null)
                break;

            if (line.Length == 0 || !line.StartsWith(DataPrefix, StringComparison.Ordinal))
                continue;

            var data = line[DataPrefix.Length..];
            if (string.Equals(data, DoneMarker, StringComparison.Ordinal))
                break;

            var chunk = ParseChunk(data, assembler);

            if (chunk.Usage is not null)
                usage = chunk.Usage;

            if (chunk.TextDelta is { Length: > 0 } delta)
            {
                assistantText.Append(delta);
                yield return new TextDeltaEvent(delta);
            }
        }

        // Аргументы тула приезжают фрагментами и осмысленны только целиком.
        var toolCalls = assembler.Build();
        foreach (var call in toolCalls)
            yield return call;

        // Ответ "только вызов тула, без слов" — обычный случай, а не сбой: с точки
        // зрения Chat Completions это валидный ответ модели. Но пустой output в
        // Langfuse UI рендерится как "undefined" и теряет единственный сигнал,
        // видный на этой генерации, — какой тул вызван и с какими аргументами.
        var output = assistantText.Length > 0
            ? assistantText.ToString()
            : DescribeToolCallsForTrace(toolCalls);

        TagPayload(activity, "output", output);

        if (usage is not null)
        {
            activity?.SetTag("gen_ai.usage.input_tokens", usage.PromptTokens);
            activity?.SetTag("gen_ai.usage.output_tokens", usage.CompletionTokens);
            activity?.SetTag("gen_ai.usage.total_tokens", usage.TotalTokens);

            if (usage.CachedPromptTokens is { } cached)
                activity?.SetTag("gen_ai.usage.cache_read.input_tokens", cached);
        }

        yield return new StreamCompletedEvent(usage);
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(string payload, CancellationToken ct)
    {
        HttpResponseMessage response = null!;

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _endpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

            Console.Error.WriteLine(
                $"[MODEL REQUEST] attempt={attempt + 1}/{MaxRetries + 1} method=POST endpoint={_endpoint}\n" +
                $"[MODEL REQUEST BODY]\n{payload}\n" +
                "[END MODEL REQUEST]");

            response = await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, ct);

            if ((int)response.StatusCode != 429 || attempt == MaxRetries)
                return response;

            response.Dispose();
            await Task.Delay((int)Math.Pow(2, attempt + 1) * 1000, ct);
        }

        return response;
    }

    private static object BuildRequestBody(
        ModelRequest request,
        string model,
        string providerName)
    {
        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = ChatCompletionsMapper.BuildMessages(request.SystemPrompt, request.History),
            ["stream"] = true,
            // Без этого провайдер не присылает usage в стриме, и учёт токенов слепнет.
            ["stream_options"] = new { include_usage = true }
        };

        if (request.Tools.Count > 0)
            body["tools"] = ChatCompletionsMapper.BuildTools(request.Tools);

        if (request.Temperature is { } temperature)
            body["temperature"] = temperature;

        // gpt-5.6-luna enables reasoning by default. Chat Completions rejects
        // function tools unless reasoning_effort is explicitly set to "none".
        // Явно заданный уровень имеет приоритет: короткие вспомогательные запросы
        // (например, название чата) идут без тулов, но рассуждения им тоже не нужны.
        if (providerName == "openai")
        {
            if (!string.IsNullOrWhiteSpace(request.ReasoningEffort))
                body["reasoning_effort"] = request.ReasoningEffort;
            else if (request.Tools.Count > 0)
                body["reasoning_effort"] = "none";
        }

        return body;
    }

    private static ChunkResult ParseChunk(string data, ToolCallAssembler assembler)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(data);
        }
        catch (JsonException)
        {
            // Провайдеры иногда шлют служебные строки (keep-alive).
            return default;
        }

        using (document)
        {
            var root = document.RootElement;
            string? textDelta = null;

            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
            {
                foreach (var choice in choices.EnumerateArray())
                {
                    if (!choice.TryGetProperty("delta", out var delta))
                        continue;

                    if (delta.TryGetProperty("content", out var content) &&
                        content.ValueKind == JsonValueKind.String)
                    {
                        textDelta = content.GetString();
                    }

                    if (delta.TryGetProperty("tool_calls", out var calls) &&
                        calls.ValueKind == JsonValueKind.Array)
                    {
                        assembler.Accept(calls);
                    }
                }
            }

            return new ChunkResult(textDelta, ParseUsage(root));
        }
    }

    private static TokenUsage? ParseUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
            return null;

        var prompt = ReadInt(usage, "prompt_tokens");
        var completion = ReadInt(usage, "completion_tokens");

        int? cached = null;
        if (usage.TryGetProperty("prompt_tokens_details", out var details) &&
            details.ValueKind == JsonValueKind.Object)
        {
            cached = ReadInt(details, "cached_tokens");
        }

        return new TokenUsage(prompt, completion, cached);

        static int ReadInt(JsonElement element, string property) =>
            element.TryGetProperty(property, out var value) && value.TryGetInt32(out var parsed) ? parsed : 0;
    }

    private void TagPayload(System.Diagnostics.Activity? activity, string kind, string payload)
    {
        if (activity is null)
            return;

        var value = _tracing.EffectiveLogPayloads
            ? LangfusePayloadRedactor.Redact(payload)
            : _tracing.ComputeSha256(payload);

        activity.SetTag($"langfuse.observation.{kind}", value);
        activity.SetTag($"{kind}.value", value);
    }

    private static string Shorten(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..maxLength] + "…";

    /// <summary>
    /// Читаемое представление вызовов тула для трейса — единственное, что стоит
    /// показать в Langfuse, когда модель не сказала ни слова.
    /// </summary>
    private static string DescribeToolCallsForTrace(IReadOnlyList<ToolCallEvent> calls) =>
        calls.Count == 0
            ? "(модель не вернула ни текста, ни вызова инструмента)"
            : string.Join(
                "\n",
                calls.Select(call => $"→ {call.Name}({call.ArgumentsJson})"));

    private readonly record struct ChunkResult(string? TextDelta, TokenUsage? Usage);
}

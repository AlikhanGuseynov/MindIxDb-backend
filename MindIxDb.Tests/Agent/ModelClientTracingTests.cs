using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;
using MindIxDb.Infrastructure.AI;
using MindIxDb.Infrastructure.Observability;

namespace MindIxDb.Tests.Agent;

/// <summary>
/// Прогон клиента модели против поддельного SSE-ответа.
///
/// Проверяет две вещи разом, которые иначе видны только на живом API:
/// разбор потока (текст, фрагментированные аргументы тула, usage) и то,
/// что Langfuse получает заполненный span.
///
/// Span здесь особенно важен: клиент — асинхронный итератор, и активность
/// живёт через несколько yield. Если бы она терялась, в Langfuse приходили бы
/// пустые наблюдения, а заметно это стало бы только постфактум.
/// </summary>
public class ModelClientTracingTests
{
    private const string SseResponse =
        """
        data: {"choices":[{"delta":{"content":"Считаю"}}]}

        data: {"choices":[{"delta":{"content":" выручку"}}]}

        data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call-1","function":{"name":"execute_sql","arguments":"{\"sql\":"}}]}}]}

        data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"select 1\"}"}}]}}]}

        data: {"choices":[{"delta":{},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":1200,"completion_tokens":40,"prompt_tokens_details":{"cached_tokens":1024}}}

        data: [DONE]

        """;

    /// <summary>
    /// GPT-5 регулярно отвечает чистым вызовом тула без единого слова
    /// комментария — валидный ответ Chat Completions, не сбой.
    /// </summary>
    private const string SseToolOnlyResponse =
        """
        data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call-2","function":{"name":"describe_tables","arguments":"{\"names\":[\"orders\"]}"}}]}}]}

        data: {"choices":[{"delta":{},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":5977,"completion_tokens":59}}

        data: [DONE]

        """;

    /// <summary>
    /// Регрессия на баг из прода: пустой output в Langfuse UI рендерится как
    /// литеральное "undefined", и единственный сигнал по этой генерации —
    /// какой тул был вызван — терялся полностью.
    /// </summary>
    [Fact]
    public async Task Tool_call_only_response_reports_tool_call_as_output()
    {
        var captured = new List<Activity>();
        using var listener = ListenToAgentSource(captured);

        var client = CreateClient(SseToolOnlyResponse);
        var events = new List<ModelStreamEvent>();

        await foreach (var modelEvent in client.StreamAsync(BuildRequest()))
            events.Add(modelEvent);

        Assert.Empty(events.OfType<TextDeltaEvent>());
        Assert.Single(events.OfType<ToolCallEvent>());

        var activity = Assert.Single(captured);
        var output = activity.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value)
            ["langfuse.observation.output"] as string;

        Assert.False(string.IsNullOrWhiteSpace(output), "output не должен быть пустым — Langfuse покажет 'undefined'");
        Assert.Contains("describe_tables", output);
        Assert.Contains("orders", output);
    }

    [Fact]
    public async Task Stream_is_parsed_and_span_is_populated()
    {
        var captured = new List<Activity>();
        using var listener = ListenToAgentSource(captured);

        var client = CreateClient(SseResponse);
        var events = new List<ModelStreamEvent>();

        await foreach (var modelEvent in client.StreamAsync(BuildRequest()))
            events.Add(modelEvent);

        // --- разбор потока ---
        var text = string.Concat(events.OfType<TextDeltaEvent>().Select(item => item.Text));
        Assert.Equal("Считаю выручку", text);

        var call = Assert.Single(events.OfType<ToolCallEvent>());
        Assert.Equal("call-1", call.CallId);
        Assert.Equal("execute_sql", call.Name);
        Assert.Equal("""{"sql":"select 1"}""", call.ArgumentsJson);

        var completed = Assert.Single(events.OfType<StreamCompletedEvent>());
        Assert.NotNull(completed.Usage);
        Assert.Equal(1200, completed.Usage!.PromptTokens);
        Assert.Equal(40, completed.Usage.CompletionTokens);
        Assert.Equal(1024, completed.Usage.CachedPromptTokens);

        // --- span для Langfuse ---
        var activity = Assert.Single(captured);
        Assert.Equal("llm.call", activity.OperationName);

        var tags = activity.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value);

        Assert.Equal("generation", tags["langfuse.observation.type"]);
        Assert.Equal("test-model", tags["gen_ai.request.model"]);
        Assert.Equal("openai", tags["gen_ai.system"]);
        Assert.Equal(1200, tags["gen_ai.usage.input_tokens"]);
        Assert.Equal(40, tags["gen_ai.usage.output_tokens"]);
        Assert.Equal(1240, tags["gen_ai.usage.total_tokens"]);
        Assert.Equal(1024, tags["gen_ai.usage.cache_read.input_tokens"]);

        // Вход и выход должны быть непустыми — иначе наблюдение в Langfuse бесполезно.
        Assert.False(string.IsNullOrWhiteSpace(tags["langfuse.observation.input"] as string));
        Assert.Contains("Считаю выручку", tags["langfuse.observation.output"] as string);
    }

    /// <summary>Активность обязана закрыться, иначе экспортёр её не отправит.</summary>
    [Fact]
    public async Task Span_is_stopped_when_stream_ends()
    {
        var captured = new List<Activity>();
        using var listener = ListenToAgentSource(captured);

        var client = CreateClient(SseResponse);

        await foreach (var _ in client.StreamAsync(BuildRequest()))
        {
        }

        var activity = Assert.Single(captured);
        Assert.NotEqual(default, activity.Duration);
    }

    [Fact]
    public async Task Http_error_surfaces_provider_message()
    {
        var client = CreateClient("""{"error":{"message":"model not found"}}""", HttpStatusCode.NotFound);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(BuildRequest()))
            {
            }
        });

        Assert.Contains("404", error.Message);
        Assert.Contains("model not found", error.Message);
    }

    [Fact]
    public async Task Reasoning_effort_is_never_sent_when_configured_for_openai()
    {
        var handler = new StubHandler(SseToolOnlyResponse, HttpStatusCode.OK);
        var client = CreateClient(SseToolOnlyResponse, provider: "openai", reasoningEffort: "low", handler: handler);

        await foreach (var _ in client.StreamAsync(BuildRequest()))
        {
        }

        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(sent.RootElement.TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public async Task Reasoning_effort_is_omitted_when_not_configured()
    {
        var handler = new StubHandler(SseToolOnlyResponse, HttpStatusCode.OK);
        var client = CreateClient(SseToolOnlyResponse, provider: "openai", reasoningEffort: null, handler: handler);

        await foreach (var _ in client.StreamAsync(BuildRequest()))
        {
        }

        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(sent.RootElement.TryGetProperty("reasoning_effort", out _));
    }

    /// <summary>
    /// Регрессия на боевой инцидент: gpt-5.6-luna отвечает 400 "Function tools
    /// with reasoning_effort are not supported ... set reasoning_effort to 'none'",
    /// когда в запросе есть tools и reasoning_effort одновременно (кроме "none").
    /// У этого агента тулы есть практически в каждом запросе, поэтому ненулевой
    /// эффорт из конфига должен молча подавляться, а не ронять каждый ход.
    /// </summary>
    [Fact]
    public async Task Reasoning_effort_none_is_sent_when_request_has_tools()
    {
        var handler = new StubHandler(SseToolOnlyResponse, HttpStatusCode.OK);
        var client = CreateClient(SseToolOnlyResponse, provider: "openai", reasoningEffort: "medium", handler: handler);

        var request = new ModelRequest
        {
            SystemPrompt = "системный промпт",
            History = new List<ThreadItem> { new UserMessageItem("покажи выручку") },
            Tools = new[] { new ToolSpec("execute_sql", "выполняет SQL", """{"type":"object"}""") }
        };

        await foreach (var _ in client.StreamAsync(request))
        {
        }

        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal("none", sent.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.True(sent.RootElement.TryGetProperty("tools", out _));
    }

    /// <summary>
    /// Без тулов (как у HistoryCompactor, который зовёт модель только на сводку)
    /// эффорт из конфига обязан доходить до провайдера — иначе конфиг мёртв.
    /// </summary>
    [Fact]
    public async Task Reasoning_effort_is_suppressed_without_tools_too()
    {
        var handler = new StubHandler(SseResponse, HttpStatusCode.OK);
        var client = CreateClient(SseResponse, provider: "openai", reasoningEffort: "medium", handler: handler);

        await foreach (var _ in client.StreamAsync(BuildRequest()))
        {
        }

        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(sent.RootElement.TryGetProperty("reasoning_effort", out _));
    }

    /// <summary>"none" разрешён провайдером вместе с tools — подавлять не нужно.</summary>
    [Fact]
    public async Task Reasoning_effort_none_is_sent_explicitly_with_tools()
    {
        var handler = new StubHandler(SseToolOnlyResponse, HttpStatusCode.OK);
        var client = CreateClient(SseToolOnlyResponse, provider: "openai", reasoningEffort: "none", handler: handler);

        var request = new ModelRequest
        {
            SystemPrompt = "системный промпт",
            History = new List<ThreadItem> { new UserMessageItem("покажи выручку") },
            Tools = new[] { new ToolSpec("execute_sql", "выполняет SQL", """{"type":"object"}""") }
        };

        await foreach (var _ in client.StreamAsync(request))
        {
        }

        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal("none", sent.RootElement.GetProperty("reasoning_effort").GetString());
    }

    /// <summary>
    /// У DeepSeek такого параметра нет — если его всё же отправить, часть
    /// провайдеров отвечает 400 на незнакомое поле вместо того, чтобы его игнорировать.
    /// </summary>
    [Fact]
    public async Task Reasoning_effort_is_never_sent_to_deepseek_even_if_configured()
    {
        var handler = new StubHandler(SseToolOnlyResponse, HttpStatusCode.OK);
        var client = CreateClient(SseToolOnlyResponse, provider: "deepseek", reasoningEffort: "high", handler: handler);

        await foreach (var _ in client.StreamAsync(BuildRequest()))
        {
        }

        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(sent.RootElement.TryGetProperty("reasoning_effort", out _));
    }

    private static ModelRequest BuildRequest() => new()
    {
        SystemPrompt = "системный промпт",
        History = new List<ThreadItem> { new UserMessageItem("покажи выручку") },
        Tools = Array.Empty<ToolSpec>()
    };

    private static ActivityListener ListenToAgentSource(List<Activity> sink)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == LangfuseTracing.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = sink.Add
        };

        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static ChatCompletionsModelClient CreateClient(
        string body,
        HttpStatusCode status = HttpStatusCode.OK,
        string provider = "openai",
        string? reasoningEffort = null,
        StubHandler? handler = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OpenAI:ApiKey"] = "test-key",
                ["DeepSeek:ApiKey"] = "test-key"
            })
            .Build();

        var tracing = new LangfuseTracing(
            Options.Create(new LangfuseOptions { LogPayloads = true }),
            new TestEnvironment(),
            new TestHashIdEncoder());

        var runtime = Options.Create(new AgentRuntimeOptions
        {
            Provider = provider,
            Model = "test-model",
            ReasoningEffort = reasoningEffort
        });

        return new ChatCompletionsModelClient(
            configuration,
            new StubHttpClientFactory(handler ?? new StubHandler(body, status)),
            tracing,
            runtime);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly StubHandler _handler;

        public StubHttpClientFactory(StubHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _body;
        private readonly HttpStatusCode _status;

        public StubHandler(string body, HttpStatusCode status)
        {
            _body = body;
            _status = status;
        }

        /// <summary>Тело последнего отправленного запроса — что клиент реально послал провайдеру.</summary>
        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "text/event-stream")
            };
        }
    }

    private sealed class TestHashIdEncoder : IHashIdEncoder
    {
        public string Encode(long id) => id.ToString();

        public long Decode(string hashId) => long.TryParse(hashId, out var value) ? value : 0;
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "MindIxDb.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}

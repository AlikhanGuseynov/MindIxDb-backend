using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MindIxDb.Application.Agent.Context;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;

namespace MindIxDb.Application.Agent;

/// <summary>
/// Агентный цикл. Заменяет собой AgentOrchestrator + AgentPlanner + AgentObserver
/// + ResultInterpreter.
///
/// Отличие от прежней схемы принципиальное: плана нет. На каждой итерации модель
/// видит всю историю и сама решает, вызвать тул или ответить. Условие выхода —
/// модель не запросила ни одного тула.
/// </summary>
public sealed class TurnRunner
{
    private readonly IModelClient _modelClient;
    private readonly ToolRegistry _tools;
    private readonly ISystemPromptBuilder _systemPromptBuilder;
    private readonly IHistoryCompactor _compactor;
    private readonly IAgentEventSink _events;
    private readonly ILogger<TurnRunner> _logger;

    private readonly int _compactionTokenLimit;
    private readonly int _keepRecentTokens;

    public TurnRunner(
        IModelClient modelClient,
        ToolRegistry tools,
        ISystemPromptBuilder systemPromptBuilder,
        IHistoryCompactor compactor,
        IAgentEventSink events,
        IOptions<AgentRuntimeOptions> options,
        ILogger<TurnRunner> logger)
    {
        _modelClient = modelClient;
        _tools = tools;
        _systemPromptBuilder = systemPromptBuilder;
        _compactor = compactor;
        _events = events;
        _logger = logger;

        _compactionTokenLimit = options.Value.CompactionTokenLimit;
        _keepRecentTokens = options.Value.KeepRecentTokens;
    }

    public async Task<TurnResult> RunAsync(
        string userInput,
        ConversationHistory history,
        AgentTurnContext context,
        CancellationToken ct = default)
    {
        history.Append(new UserMessageItem(userInput));

        await _events.EmitAsync(new TurnStartedEvent
        {
            ChatId = context.ChatId,
            MessageId = context.MessageId
        }, ct);

        // Системный промпт неизменен между итерациями — это и включает prefix caching.
        var systemPrompt = await _systemPromptBuilder.BuildAsync(context, ct);

        var iteration = 0;
        string? lastAssistantText = null;

        try
        {
            while (iteration < context.MaxIterations)
            {
                await MaybeCompactAsync(history, context, ct);
                iteration++;

                var request = new ModelRequest
                {
                    SystemPrompt = systemPrompt,
                    History = history.Snapshot(),
                    Tools = _tools.Specs
                };

                var step = await ConsumeModelStreamAsync(request, context, ct);

                if (!string.IsNullOrWhiteSpace(step.AssistantText))
                {
                    history.Append(new AssistantMessageItem(step.AssistantText));
                    lastAssistantText = step.AssistantText;
                }

                // Модель ничего не запросила — работа закончена.
                if (step.ToolCalls.Count == 0)
                {
                    var answer = lastAssistantText ?? string.Empty;

                    await _events.EmitAsync(new TurnCompletedEvent
                    {
                        ChatId = context.ChatId,
                        MessageId = context.MessageId,
                        FinalAnswer = answer,
                        Iterations = iteration
                    }, ct);

                    return TurnResult.Completed(answer, iteration);
                }

                await ExecuteToolCallsAsync(step.ToolCalls, history, context, ct);
            }

            // Лимит итераций. Отдаём то, что успели сказать, — это лучше пустоты.
            var partial = lastAssistantText ?? "Не удалось завершить анализ за отведённое число шагов.";

            await _events.EmitAsync(new TurnFailedEvent
            {
                ChatId = context.ChatId,
                MessageId = context.MessageId,
                Error = partial,
                StopReason = "MaxIterations"
            }, ct);

            return TurnResult.Failed(partial, iteration, "MaxIterations");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Agent turn failed for chat {ChatId}", context.ChatId);

            await _events.EmitAsync(new TurnFailedEvent
            {
                ChatId = context.ChatId,
                MessageId = context.MessageId,
                Error = ex.Message,
                StopReason = "Exception"
            }, ct);

            return TurnResult.Failed(ex.Message, iteration, "Exception");
        }
    }

    private async Task MaybeCompactAsync(
        ConversationHistory history,
        AgentTurnContext context,
        CancellationToken ct)
    {
        if (!history.NeedsCompaction(_compactionTokenLimit))
            return;

        var cut = history.FindCompactionCut(_keepRecentTokens);
        if (cut <= 0)
            return;

        var summary = await _compactor.SummarizeAsync(history.Items.Take(cut).ToList(), ct);
        var compacted = history.ApplyCompaction(cut, summary);

        if (compacted > 0)
        {
            await _events.EmitAsync(new CompactionAppliedEvent
            {
                ChatId = context.ChatId,
                MessageId = context.MessageId,
                ItemsCompacted = compacted
            }, ct);
        }
    }

    private async Task<ModelStep> ConsumeModelStreamAsync(
        ModelRequest request,
        AgentTurnContext context,
        CancellationToken ct)
    {
        var assistantText = new StringBuilder();
        var toolCalls = new List<ToolCallEvent>();
        string? textItemId = null;

        await foreach (var modelEvent in _modelClient.StreamAsync(request, ct))
        {
            switch (modelEvent)
            {
                case TextDeltaEvent delta:
                    if (textItemId is null)
                    {
                        textItemId = Guid.NewGuid().ToString("n");
                        await _events.EmitAsync(new ItemStartedEvent
                        {
                            ChatId = context.ChatId,
                            MessageId = context.MessageId,
                            ItemId = textItemId,
                            Kind = "Text"
                        }, ct);
                    }

                    assistantText.Append(delta.Text);

                    await _events.EmitAsync(new ItemDeltaEvent
                    {
                        ChatId = context.ChatId,
                        MessageId = context.MessageId,
                        ItemId = textItemId,
                        TextDelta = delta.Text
                    }, ct);
                    break;

                case ToolCallEvent call:
                    toolCalls.Add(call);
                    break;

                case StreamCompletedEvent:
                    break;
            }
        }

        if (textItemId is not null)
        {
            await _events.EmitAsync(new ItemCompletedEvent
            {
                ChatId = context.ChatId,
                MessageId = context.MessageId,
                ItemId = textItemId,
                Success = true,
                Text = assistantText.ToString()
            }, ct);
        }

        return new ModelStep(assistantText.ToString(), toolCalls);
    }

    /// <summary>
    /// Выполняет вызовы последовательно и записывает результаты в порядке вызовов:
    /// протокол требует, чтобы каждому tool_call соответствовал tool-результат
    /// в том же порядке.
    ///
    /// Последовательно — намеренно. Почти каждый тул обращается к AppDbContext
    /// (напрямую либо через SqlExecutor / SchemaCatalog), а он не рассчитан на
    /// параллельное использование: два одновременных вызова дают
    /// «A second operation was started on this context». Настоящая параллельность
    /// потребовала бы IDbContextFactory, а выигрыш мал — за ход обычно один-два вызова.
    /// </summary>
    private async Task ExecuteToolCallsAsync(
        IReadOnlyList<ToolCallEvent> calls,
        ConversationHistory history,
        AgentTurnContext context,
        CancellationToken ct)
    {
        // Сначала в историю ложатся все вызовы: Chat Completions ожидает их
        // одним assistant-сообщением, а уже потом — результаты.
        foreach (var call in calls)
        {
            history.Append(new ToolCallItem(call.CallId, call.Name, call.ArgumentsJson));

            await _events.EmitAsync(new ItemStartedEvent
            {
                ChatId = context.ChatId,
                MessageId = context.MessageId,
                ItemId = call.CallId,
                Kind = call.Name,
                Title = call.Name
            }, ct);
        }

        foreach (var call in calls)
        {
            var outcome = await _tools.InvokeAsync(
                call.Name,
                new ToolInvocation(call.CallId, call.ArgumentsJson, context),
                ct);

            var (content, truncated) = OutputTruncator.Truncate(outcome.ModelVisibleContent);

            history.Append(new ToolResultItem(
                call.CallId,
                call.Name,
                content,
                outcome.Success,
                truncated || outcome.Truncated));

            await _events.EmitAsync(new ItemCompletedEvent
            {
                ChatId = context.ChatId,
                MessageId = context.MessageId,
                ItemId = call.CallId,
                Success = outcome.Success,
                Text = outcome.Success ? outcome.Title : outcome.Error,
                ArtifactKind = outcome.ArtifactKind,
                ArtifactJson = SerializeArtifact(outcome.Artifact),
                Error = outcome.Error
            }, ct);
        }
    }

    /// <summary>
    /// Артефакт уже может быть JSON-строкой (результат запроса приходит именно так).
    /// Повторная сериализация превратила бы объект в строковый литерал, и фронт
    /// получил бы экранированный текст вместо таблицы.
    /// </summary>
    private static string? SerializeArtifact(object? artifact) => artifact switch
    {
        null => null,
        string raw => raw,
        _ => JsonSerializer.Serialize(artifact)
    };

    private sealed record ModelStep(string AssistantText, IReadOnlyList<ToolCallEvent> ToolCalls);
}

public sealed record TurnResult(string Answer, int Iterations, bool Success, string? StopReason)
{
    public static TurnResult Completed(string answer, int iterations) =>
        new(answer, iterations, Success: true, StopReason: "Answered");

    public static TurnResult Failed(string answer, int iterations, string stopReason) =>
        new(answer, iterations, Success: false, stopReason);
}

/// <summary>
/// Строит неизменяемый системный префикс: инструкции + карта таблиц
/// (имена, DisplayName, однострочные описания — без колонок).
/// Детали по колонкам модель добирает тулами describe_tables / search_columns.
/// </summary>
public interface ISystemPromptBuilder
{
    Task<string> BuildAsync(AgentTurnContext context, CancellationToken ct = default);
}

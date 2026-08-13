using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Application.DTOs;
using MindixDb.Domain.Entities;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Orchestration;

namespace MindIxDb.Application.Agent;

/// <summary>
/// Транслирует события цикла в существующий контракт SignalR.
///
/// Контракт сохранён целиком, включая парность: за stepStarted всегда идёт
/// stepUpdated, за stepCompleted — тоже stepUpdated. Фронт читает обе формы,
/// и рассинхрон здесь выглядел бы как «шаги не обновляются».
///
/// Единственное, что изменилось по существу: шаги больше не заливаются авансом
/// из плана, а появляются по мере выполнения. Для фронта это тот же поток событий,
/// просто список растёт постепенно.
///
/// Пишет собственную персистенцию, а не переиспользует AgentTraceWriter: тот
/// принимает AgentExecutionContext и AgentExecutionStep и вытягивает порядок шага
/// из плана — то есть завязан на модель, которой в новом движке нет.
/// </summary>
public sealed class SignalRAgentEventSink : IAgentEventSink
{
    private const int TablePreviewLimit = 30;

    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;

    // Один экземпляр обслуживает один ход, поэтому состояние хранится прямо здесь.
    private readonly Dictionary<string, MessageStep> _stepsByItemId = new(StringComparer.Ordinal);
    private int _order;

    public SignalRAgentEventSink(AppDbContext db, IHubContext<ChatHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    public Task EmitAsync(AgentEvent agentEvent, CancellationToken ct = default) => agentEvent switch
    {
        TurnStartedEvent started => OnTurnStartedAsync(started, ct),
        ItemStartedEvent started => OnItemStartedAsync(started, ct),
        ItemDeltaEvent => Task.CompletedTask,
        ItemCompletedEvent completed => OnItemCompletedAsync(completed, ct),
        CompactionAppliedEvent => Task.CompletedTask,
        TurnCompletedEvent completed => OnTurnFinishedAsync(completed.ChatId, completed.MessageId, completed.FinalAnswer, null, ct),
        TurnFailedEvent failed => OnTurnFinishedAsync(failed.ChatId, failed.MessageId, failed.Error, failed.Error, ct),
        _ => Task.CompletedTask
    };

    private Task OnTurnStartedAsync(TurnStartedEvent started, CancellationToken ct) =>
        Group(started.ChatId).SendAsync(
            "updateStatus",
            new UpdateStatusDto
            {
                MessageId = started.MessageId,
                Status = "running",
                Detail = "агент начал работу",
                UpdatedAt = DateTime.UtcNow
            },
            ct);

    private async Task OnItemStartedAsync(ItemStartedEvent started, CancellationToken ct)
    {
        var order = ++_order;

        var step = new MessageStep
        {
            Id = Guid.NewGuid(),
            MessageId = started.MessageId,
            StepId = Shorten(started.ItemId, 64),
            Type = Shorten(started.Kind, 64),
            Status = "Running",
            StartedAt = DateTime.UtcNow,
            ArgsJson = ChatMessageStepExtensions.BuildArgsJsonWithMetadata(
                args: null,
                order: order,
                title: started.Title ?? started.Kind,
                description: null)
        };

        _db.MessageSteps.Add(step);
        await _db.SaveChangesAsync(ct);

        _stepsByItemId[started.ItemId] = step;

        await Group(started.ChatId).SendAsync("stepStarted", step.ToDto(), ct);
        await Group(started.ChatId).SendAsync("stepUpdated", step.ToChatStepUpdateDto(started.MessageId, order), ct);
    }

    private async Task OnItemCompletedAsync(ItemCompletedEvent completed, CancellationToken ct)
    {
        if (_stepsByItemId.TryGetValue(completed.ItemId, out var step))
        {
            step.Status = completed.Success ? "Success" : "Failed";
            step.FinishedAt = DateTime.UtcNow;
            step.Error = completed.Error;
            step.OutputJson = completed.Text is null ? null : JsonSerializer.Serialize(new { text = completed.Text });

            _db.MessageSteps.Update(step);
            await _db.SaveChangesAsync(ct);

            var update = step.ToChatStepUpdateDto(completed.MessageId, _order);
            await Group(completed.ChatId).SendAsync("stepCompleted", update, ct);
            await Group(completed.ChatId).SendAsync("stepUpdated", update, ct);
        }

        await EmitPartAsync(completed, ct);
    }

    private async Task EmitPartAsync(ItemCompletedEvent completed, CancellationToken ct)
    {
        var stepId = completed.ItemId;

        if (!completed.Success)
        {
            var payload = JsonSerializer.Serialize(new
            {
                stepId,
                message = completed.Error ?? "Неизвестная ошибка",
                presentation = MessagePartPresentation.CollapsedError(stepId, "ошибка инструмента"),
                analyticalMetadata = (object?)null
            });

            await AddAndEmitPartAsync(completed, "Error", payload, ct);
            return;
        }

        switch (completed.ArtifactKind)
        {
            case "Table" when completed.ArtifactJson is { Length: > 0 } tableJson:
                await AddTablePartAsync(completed, stepId, completed.Text ?? "Результат запроса", tableJson, ct);
                return;

            case "Chart" when completed.ArtifactJson is { Length: > 0 } chartJson:
            {
                var payload = JsonSerializer.Serialize(new
                {
                    stepId,
                    title = completed.Text ?? "График",
                    spec = JsonSerializer.Deserialize<JsonElement>(chartJson),
                    presentation = MessagePartPresentation.VisibleArtifact(stepId, "график по результату запроса"),
                    analyticalMetadata = (object?)null
                });

                await AddAndEmitPartAsync(completed, "Chart", payload, ct);
                return;
            }
        }

        // Текстовый ответ модели — единственное, что показывается как основной ответ.
        if (completed.ArtifactKind is null && completed.Text is { Length: > 0 } text)
        {
            var payload = JsonSerializer.Serialize(new
            {
                stepId,
                text,
                presentation = MessagePartPresentation.Final(stepId, "ответ агента"),
                analyticalMetadata = (object?)null
            });

            await AddAndEmitPartAsync(completed, "Text", payload, ct);
        }
    }

    /// <summary>
    /// Полная таблица уходит в TableResult, а в сообщение кладётся ссылка с превью.
    /// Формат payload сохранён в точности — фронт уже умеет его читать.
    /// </summary>
    private async Task AddTablePartAsync(
        ItemCompletedEvent completed,
        string stepId,
        string title,
        string tableJson,
        CancellationToken ct)
    {
        using var document = JsonDocument.Parse(tableJson);
        var root = document.RootElement;

        if (!root.TryGetProperty("columns", out var columns) || !root.TryGetProperty("rows", out var rows))
            return;

        var rowCount = root.TryGetProperty("rowCount", out var rowCountElement) &&
                       rowCountElement.ValueKind == JsonValueKind.Number
            ? rowCountElement.GetInt32()
            : rows.GetArrayLength();

        var truncated = root.TryGetProperty("truncated", out var truncatedElement) &&
                        truncatedElement.ValueKind == JsonValueKind.True;

        var preview = rows.EnumerateArray()
            .Take(TablePreviewLimit)
            .Select(row => JsonSerializer.Deserialize<object?[]>(row.GetRawText()) ?? Array.Empty<object?>())
            .ToList();

        var chatId = await _db.Messages
            .Where(message => message.Id == completed.MessageId)
            .Select(message => message.ChatId)
            .FirstOrDefaultAsync(ct);

        var tableResult = new TableResult
        {
            Id = Guid.NewGuid(),
            MessageId = completed.MessageId,
            ChatId = chatId,
            StepId = Shorten(stepId, 64),
            ColumnsJson = columns.GetRawText(),
            RowsJson = rows.GetRawText(),
            RowCount = rowCount,
            Truncated = truncated,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        };

        _db.TableResults.Add(tableResult);
        await _db.SaveChangesAsync(ct);

        var payload = JsonSerializer.Serialize(new
        {
            stepId,
            title,
            columns = JsonSerializer.Deserialize<JsonElement>(columns.GetRawText()),
            presentation = MessagePartPresentation.VisibleArtifact(stepId, "результат запроса"),
            analyticalMetadata = (object?)null,
            tableRef = new
            {
                resultId = tableResult.Id,
                preview,
                previewLimit = TablePreviewLimit,
                rowCount,
                truncated
            }
        });

        await AddAndEmitPartAsync(completed, "Table", payload, ct);
    }

    private async Task AddAndEmitPartAsync(
        ItemCompletedEvent completed,
        string type,
        string payloadJson,
        CancellationToken ct)
    {
        var lastOrder = await _db.MessageParts
            .Where(part => part.MessageId == completed.MessageId)
            .MaxAsync(part => (int?)part.Order, ct);

        var messagePart = new MessagePart
        {
            Id = Guid.NewGuid(),
            MessageId = completed.MessageId,
            Order = (lastOrder ?? 0) + 1,
            Type = type,
            PayloadJson = payloadJson,
            CreatedAt = DateTime.UtcNow
        };

        _db.MessageParts.Add(messagePart);
        await _db.SaveChangesAsync(ct);

        await Group(completed.ChatId).SendAsync("messagePartAdded", ToDto(messagePart), ct);
    }

    private async Task OnTurnFinishedAsync(
        long chatId,
        Guid messageId,
        string answer,
        string? error,
        CancellationToken ct)
    {
        var message = await _db.Messages.FirstOrDefaultAsync(item => item.Id == messageId, ct);
        if (message is null)
            return;

        message.Answer = answer;
        message.Status = error is null ? MessageStatus.Success : MessageStatus.Failed;
        message.ErrorMessage = error;

        await _db.SaveChangesAsync(ct);

        await Group(chatId).SendAsync(
            "updateStatus",
            new UpdateStatusDto
            {
                MessageId = messageId,
                Status = error is null ? "completed" : "failed",
                Detail = error,
                UpdatedAt = DateTime.UtcNow
            },
            ct);
    }

    private IClientProxy Group(long chatId) => _hub.Clients.Group("chat_" + chatId);

    private static MessagePartResDto ToDto(MessagePart part) => new()
    {
        Id = part.Id,
        MessageId = part.MessageId,
        Order = part.Order,
        Type = part.Type,
        PayloadJson = JsonDocument.Parse(part.PayloadJson).RootElement.Clone(),
        CreatedAt = part.CreatedAt,
        MetadataJson = MessagePartMetadata.Extract(part.PayloadJson)
    };

    private static string Shorten(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}

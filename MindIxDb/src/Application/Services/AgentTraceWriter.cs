using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MindixDb.Application.DTOs;
using MindixDb.Domain.Entities;
using MindIxDb.Application.Orchestration;
using mindixdb.Infrastructure.DbContexts;

public sealed class AgentTraceWriter
{
    private const int TablePreviewLimit = 30;
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;

    public AgentTraceWriter(AppDbContext db, IHubContext<ChatHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task EmitStatusAsync(AgentExecutionContext context, string status, string? detail, CancellationToken ct)
    {
        var dto = new UpdateStatusDto
        {
            MessageId = context.MessageId,
            Status = status,
            Detail = detail,
            UpdatedAt = DateTime.UtcNow
        };

        await _hub.Clients.Group("chat_" + context.ChatId).SendAsync("updateStatus", dto, ct);
    }

    public async Task PersistPlanAsync(AgentExecutionContext context, AgentExecutionPlan plan, CancellationToken ct)
    {
        var step = new MessageStep
        {
            Id = Guid.NewGuid(),
            MessageId = context.MessageId,
            StepId = $"plan-r{plan.Revision}",
            Type = "Plan",
            ArgsJson = JsonSerializer.Serialize(new { revision = plan.Revision, plan.Summary }),
            OutputJson = JsonSerializer.Serialize(plan),
            Status = "Success",
            StartedAt = DateTime.UtcNow,
            FinishedAt = DateTime.UtcNow
        };

        _db.MessageSteps.Add(step);
        await _db.SaveChangesAsync(ct);

        await SyncPlannedStepsAsync(context, plan, ct);
    }

    public async Task<MessageStep> StartStepAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        string type,
        object args,
        CancellationToken ct)
    {
        var persisted = await _db.MessageSteps
            .FirstOrDefaultAsync(x => x.MessageId == context.MessageId && x.StepId == step.Id, ct)
            ?? new MessageStep
            {
                Id = Guid.NewGuid(),
                MessageId = context.MessageId,
                StepId = step.Id
            };

        persisted.Type = type;
        persisted.ArgsJson = ChatMessageStepExtensions.BuildArgsJsonWithMetadata(
            args,
            ResolveStepOrder(context, step.Id),
            step.Title,
            step.Goal);
        persisted.Status = "Running";
        persisted.StartedAt = DateTime.UtcNow;
        persisted.FinishedAt = null;
        persisted.Error = null;

        if (_db.Entry(persisted).State == EntityState.Detached)
            _db.MessageSteps.Add(persisted);

        await _db.SaveChangesAsync(ct);
        await _hub.Clients.Group("chat_" + context.ChatId).SendAsync("stepStarted", persisted.ToDto(), ct);
        await _hub.Clients.Group("chat_" + context.ChatId)
            .SendAsync("stepUpdated", persisted.ToChatStepUpdateDto(context.MessageId, ResolveStepOrder(context, step.Id)), ct);
        return persisted;
    }

    public async Task CompleteStepAsync(
        AgentExecutionContext context,
        MessageStep step,
        string status,
        object? output,
        string? error,
        CancellationToken ct)
    {
        step.Status = status;
        step.FinishedAt = DateTime.UtcNow;
        step.Error = error;
        step.OutputJson = output is null ? null : JsonSerializer.Serialize(output);

        _db.MessageSteps.Update(step);
        await _db.SaveChangesAsync(ct);

        var stepUpdate = step.ToChatStepUpdateDto(context.MessageId, ResolveStepOrder(context, step.StepId));
        await _hub.Clients.Group("chat_" + context.ChatId).SendAsync("stepCompleted", stepUpdate, ct);
        await _hub.Clients.Group("chat_" + context.ChatId).SendAsync("stepUpdated", stepUpdate, ct);
    }

    public Task AddTextPartAsync(AgentExecutionContext context, string stepId, string text, CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(new
        {
            stepId,
            text
        });

        return AddAndEmitPartAsync(context.ChatId, context.MessageId, "Text", payloadJson, ct);
    }

    public Task AddErrorPartAsync(AgentExecutionContext context, string stepId, string error, CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(new
        {
            stepId,
            message = error
        });

        return AddAndEmitPartAsync(context.ChatId, context.MessageId, "Error", payloadJson, ct);
    }

    public async Task AddTablePartAsync(
        AgentExecutionContext context,
        string stepId,
        string title,
        string tableJson,
        CancellationToken ct)
    {
        var payloadJson = await BuildAndPersistTableRefPayloadAsync(context, stepId, title, tableJson, TablePreviewLimit, ct);
        await AddAndEmitPartAsync(context.ChatId, context.MessageId, "Table", payloadJson, ct);
    }

    public Task AddChartPartAsync(
        AgentExecutionContext context,
        string stepId,
        string title,
        object spec,
        CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(new
        {
            stepId,
            title,
            spec
        });

        return AddAndEmitPartAsync(context.ChatId, context.MessageId, "Chart", payloadJson, ct);
    }

    private async Task AddAndEmitPartAsync(long chatId, Guid messageId, string type, string payloadJson, CancellationToken ct)
    {
        var order = await GetNextPartOrderAsync(messageId, ct);
        var part = new MessagePart
        {
            Id = Guid.NewGuid(),
            MessageId = messageId,
            Order = order,
            Type = type,
            PayloadJson = payloadJson,
            CreatedAt = DateTime.UtcNow
        };

        _db.MessageParts.Add(part);
        await _db.SaveChangesAsync(ct);

        var dto = new MessagePartResDto
        {
            Id = part.Id,
            MessageId = part.MessageId,
            Order = part.Order,
            Type = part.Type,
            PayloadJson = ParseJsonElement(part.PayloadJson),
            CreatedAt = part.CreatedAt,
            MetadataJson = ExtractPartMetadata(part.PayloadJson)
        };

        await _hub.Clients.Group("chat_" + chatId).SendAsync("messagePartAdded", dto, ct);
    }

    private async Task<int> GetNextPartOrderAsync(Guid messageId, CancellationToken ct)
    {
        var last = await _db.MessageParts
            .Where(x => x.MessageId == messageId)
            .MaxAsync(x => (int?)x.Order, ct);

        return (last ?? 0) + 1;
    }

    private async Task<string> BuildAndPersistTableRefPayloadAsync(
        AgentExecutionContext context,
        string stepId,
        string title,
        string tableJson,
        int previewLimit,
        CancellationToken ct)
    {
        using var tableDoc = JsonDocument.Parse(tableJson);
        var root = tableDoc.RootElement;
        var columnsEl = root.GetProperty("columns");
        var rowsEl = root.GetProperty("rows");
        var rowCount = root.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.ValueKind == JsonValueKind.Number
            ? rowCountEl.GetInt32()
            : rowsEl.GetArrayLength();
        var truncated = root.TryGetProperty("truncated", out var truncatedEl) && truncatedEl.ValueKind == JsonValueKind.True;

        var preview = new List<object?[]>();
        foreach (var row in rowsEl.EnumerateArray().Take(previewLimit))
        {
            preview.Add(JsonSerializer.Deserialize<object?[]>(row.GetRawText()) ?? Array.Empty<object?>());
        }

        var tableResult = new TableResult
        {
            Id = Guid.NewGuid(),
            MessageId = context.MessageId,
            ChatId = context.ChatId,
            ProjectId = context.ProjectId,
            DatabaseId = context.DatabaseId,
            StepId = stepId,
            ColumnsJson = columnsEl.GetRawText(),
            RowsJson = rowsEl.GetRawText(),
            RowCount = rowCount,
            Truncated = truncated,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        };

        _db.TableResults.Add(tableResult);
        await _db.SaveChangesAsync(ct);

        return JsonSerializer.Serialize(new
        {
            stepId,
            title,
            columns = JsonSerializer.Deserialize<object>(columnsEl.GetRawText()),
            tableRef = new
            {
                resultId = tableResult.Id,
                preview,
                previewLimit,
                rowCount,
                truncated
            }
        });
    }

    private static JsonElement ParseJsonElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static JsonElement? ExtractPartMetadata(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var metadata = new Dictionary<string, object?>();
            if (root.TryGetProperty("stepId", out var stepIdEl))
                metadata["stepId"] = stepIdEl.GetString();
            if (root.TryGetProperty("title", out var titleEl))
                metadata["title"] = titleEl.GetString();
            if (metadata.Count == 0)
                return null;

            using var metadataDoc = JsonDocument.Parse(JsonSerializer.Serialize(metadata));
            return metadataDoc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    private async Task SyncPlannedStepsAsync(AgentExecutionContext context, AgentExecutionPlan plan, CancellationToken ct)
    {
        var existing = await _db.MessageSteps
            .Where(x => x.MessageId == context.MessageId)
            .ToDictionaryAsync(x => x.StepId, ct);

        foreach (var planStep in plan.Steps.Select((step, index) => new { Step = step, Order = index + 1 }))
        {
            if (!existing.TryGetValue(planStep.Step.Id, out var persisted))
            {
                persisted = new MessageStep
                {
                    Id = Guid.NewGuid(),
                    MessageId = context.MessageId,
                    StepId = planStep.Step.Id,
                    StartedAt = DateTime.UtcNow
                };
                _db.MessageSteps.Add(persisted);
            }

            persisted.Type = planStep.Step.Type;
            persisted.ArgsJson = ChatMessageStepExtensions.BuildArgsJsonWithMetadata(
                new
                {
                    goal = planStep.Step.Goal,
                    dependsOn = planStep.Step.DependsOn,
                    toolKind = planStep.Step.ToolKind
                },
                planStep.Order,
                planStep.Step.Title,
                planStep.Step.Goal);

            if (string.Equals(persisted.Status, "Success", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(persisted.Status, "Failed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(persisted.Status, "Running", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            persisted.Status = "Pending";
            persisted.FinishedAt = null;
            persisted.Error = null;
        }

        await _db.SaveChangesAsync(ct);

        foreach (var step in await _db.MessageSteps
                     .Where(x => x.MessageId == context.MessageId && x.Type != "Plan")
                     .OrderBy(x => x.StartedAt)
                     .ThenBy(x => x.Id)
                     .ToListAsync(ct))
        {
            await _hub.Clients.Group("chat_" + context.ChatId)
                .SendAsync("stepUpdated", step.ToChatStepUpdateDto(context.MessageId), ct);
        }
    }

    private static int ResolveStepOrder(AgentExecutionContext context, string stepId)
    {
        var match = context.Plan?.Steps
            .Select((step, index) => new { step.Id, Order = index + 1 })
            .FirstOrDefault(x => string.Equals(x.Id, stepId, StringComparison.OrdinalIgnoreCase));

        return match?.Order ?? 0;
    }
}

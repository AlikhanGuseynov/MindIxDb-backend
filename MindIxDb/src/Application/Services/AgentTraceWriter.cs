using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MindixDb.Application.DTOs;
using MindixDb.Domain.Entities;
using MindIxDb.Application.Orchestration;
using mindixdb.Infrastructure.DbContexts;

public sealed class AgentTraceWriter
{
    private const int TablePreviewLimit = 30;
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;
    private readonly AgentRuntimeOptions _options;

    public AgentTraceWriter(AppDbContext db, IHubContext<ChatHub> hub, IOptions<AgentRuntimeOptions> options)
    {
        _db = db;
        _hub = hub;
        _options = options.Value;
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
            step.Goal,
            analyticalPurpose: ResolveStepMetadata(step, "analyticalPurpose") ?? step.Goal,
            hypothesisId: ResolveStepMetadata(step, "hypothesisId"),
            evidenceIds: ResolveStepMetadataList(step, "evidenceIds"),
            presentationMode: ResolveStepMetadata(step, "presentationMode"));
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

    public Task<MessagePartResDto> AddTextPartAsync(
        AgentExecutionContext context,
        string stepId,
        string text,
        MessagePartPresentation presentation,
        CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(new
        {
            stepId,
            text,
            presentation,
            analyticalMetadata = BuildAnalyticalMetadata(context, stepId, presentation)
        });

        return AddAndEmitPartAsync(context.ChatId, context.MessageId, "Text", payloadJson, ct);
    }

    public Task<MessagePartResDto> AddErrorPartAsync(
        AgentExecutionContext context,
        string stepId,
        string error,
        MessagePartPresentation presentation,
        CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(new
        {
            stepId,
            message = error,
            presentation,
            analyticalMetadata = BuildAnalyticalMetadata(context, stepId, presentation)
        });

        return AddAndEmitPartAsync(context.ChatId, context.MessageId, "Error", payloadJson, ct);
    }

    public async Task<MessagePartResDto> AddTablePartAsync(
        AgentExecutionContext context,
        string stepId,
        string title,
        string tableJson,
        MessagePartPresentation presentation,
        CancellationToken ct)
    {
        var payloadJson = await BuildAndPersistTableRefPayloadAsync(
            context,
            stepId,
            title,
            tableJson,
            presentation,
            TablePreviewLimit,
            ct);
        return await AddAndEmitPartAsync(context.ChatId, context.MessageId, "Table", payloadJson, ct);
    }

    public Task<MessagePartResDto> AddChartPartAsync(
        AgentExecutionContext context,
        string stepId,
        string title,
        object spec,
        MessagePartPresentation presentation,
        CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(new
        {
            stepId,
            title,
            spec,
            presentation,
            analyticalMetadata = BuildAnalyticalMetadata(context, stepId, presentation)
        });

        return AddAndEmitPartAsync(context.ChatId, context.MessageId, "Chart", payloadJson, ct);
    }

    public async Task<MessagePartResDto?> PromotePartPresentationAsync(
        long chatId,
        Guid partId,
        MessagePartPresentation presentation,
        CancellationToken ct)
    {
        var part = await _db.MessageParts.FirstOrDefaultAsync(x => x.Id == partId, ct);
        if (part is null)
            return null;

        var payload = JsonNode.Parse(part.PayloadJson)?.AsObject();
        if (payload is null)
            return null;

        payload["presentation"] = JsonSerializer.SerializeToNode(presentation);
        if (payload["analyticalMetadata"] is JsonObject analyticalMetadata)
        {
            analyticalMetadata["presentationMode"] = presentation.Visibility;
            analyticalMetadata["presentation"] = JsonSerializer.SerializeToNode(ToPresentationSnapshot(presentation));
        }
        part.PayloadJson = payload.ToJsonString();

        _db.MessageParts.Update(part);
        await _db.SaveChangesAsync(ct);

        var dto = ToDto(part);
        await _hub.Clients.Group("chat_" + chatId).SendAsync("messagePartUpdated", dto, ct);
        return dto;
    }

    private async Task<MessagePartResDto> AddAndEmitPartAsync(long chatId, Guid messageId, string type, string payloadJson, CancellationToken ct)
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

        var dto = ToDto(part);

        await _hub.Clients.Group("chat_" + chatId).SendAsync("messagePartAdded", dto, ct);
        return dto;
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
        MessagePartPresentation presentation,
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
            presentation,
            analyticalMetadata = BuildAnalyticalMetadata(context, stepId, presentation),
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

    private static MessagePartResDto ToDto(MessagePart part)
    {
        return new MessagePartResDto
        {
            Id = part.Id,
            MessageId = part.MessageId,
            Order = part.Order,
            Type = part.Type,
            PayloadJson = ParseJsonElement(part.PayloadJson),
            CreatedAt = part.CreatedAt,
            MetadataJson = MessagePartMetadata.Extract(part.PayloadJson)
        };
    }

    private static JsonElement? ExtractPartMetadata(string payloadJson)
    {
        return MessagePartMetadata.Extract(payloadJson);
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
                planStep.Step.Goal,
                analyticalPurpose: ResolveStepMetadata(planStep.Step, "analyticalPurpose") ?? planStep.Step.Goal,
                hypothesisId: ResolveStepMetadata(planStep.Step, "hypothesisId"),
                evidenceIds: ResolveStepMetadataList(planStep.Step, "evidenceIds"),
                presentationMode: ResolveStepMetadata(planStep.Step, "presentationMode"));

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

    private static string? ResolveStepMetadata(AgentExecutionStep step, string key)
    {
        return step.Metadata.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;
    }

    private static IEnumerable<string> ResolveStepMetadataList(AgentExecutionStep step, string key)
    {
        var value = ResolveStepMetadata(step, key);
        if (string.IsNullOrWhiteSpace(value))
            return Array.Empty<string>();

        return value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => !string.IsNullOrWhiteSpace(item));
    }

    private AnalyticalMessagePartMetadata? BuildAnalyticalMetadata(
        AgentExecutionContext context,
        string stepId,
        MessagePartPresentation presentation)
    {
        if (!_options.EnableAnalyticalMessageMetadata)
            return null;

        var step = context.Plan?.Steps.FirstOrDefault(x => string.Equals(x.Id, stepId, StringComparison.OrdinalIgnoreCase));
        context.Results.TryGetValue(stepId, out var observation);

        var evidence = observation?.Evidence
            ?? context.Investigation.Evidence.Select(item => item.Statement).ToList();
        var caveats = observation is not null
            ? observation.Assumptions.Concat(observation.RemainingUnknowns).ToList()
            : context.Investigation.Assumptions.Select(item => item.Statement)
                .Concat(context.Investigation.RemainingUnknowns.Select(item => item.Statement))
                .ToList();
        var contradictions = observation?.Contradictions
            ?? context.Investigation.Contradictions.Select(item => item.Statement).ToList();
        var remainingUnknowns = observation?.RemainingUnknowns
            ?? context.Investigation.RemainingUnknowns.Select(item => item.Statement).ToList();
        var confidenceScore = observation?.ConfidenceScore ?? context.RunState.ConfidenceScore;

        return new AnalyticalMessagePartMetadata(
            stepId,
            step is null ? null : ResolveStepMetadata(step, "analyticalPurpose"),
            step is null ? null : ResolveStepMetadata(step, "hypothesisId"),
            observation?.Hypothesis,
            observation?.HypothesisStatus,
            evidence.Where(item => !string.IsNullOrWhiteSpace(item)).Take(5).ToList(),
            caveats.Where(item => !string.IsNullOrWhiteSpace(item)).Take(5).ToList(),
            contradictions.Where(item => !string.IsNullOrWhiteSpace(item)).Take(5).ToList(),
            remainingUnknowns.Where(item => !string.IsNullOrWhiteSpace(item)).Take(5).ToList(),
            observation?.InformationGain,
            confidenceScore,
            ResolveConfidenceLevel(confidenceScore),
            observation?.ContradictionRisk,
            observation?.AnswerReady ?? false,
            presentation.Visibility,
            ToPresentationSnapshot(presentation));
    }

    private static MessagePartPresentationSnapshot ToPresentationSnapshot(MessagePartPresentation presentation)
    {
        return new MessagePartPresentationSnapshot(
            presentation.Role,
            presentation.Visibility,
            presentation.Group,
            presentation.StepId,
            presentation.Reason);
    }

    private static string ResolveConfidenceLevel(double? confidenceScore)
    {
        if (!confidenceScore.HasValue)
            return "Low";

        return confidenceScore.Value switch
        {
            >= 0.75 => "High",
            >= 0.5 => "Medium",
            _ => "Low"
        };
    }
}

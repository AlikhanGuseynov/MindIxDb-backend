using System.Text.Json;
using MindixDb.Domain.Entities;

namespace MindixDb.Application.DTOs;

public sealed class ChatMessageStepDto
{
    public string Id { get; set; } = string.Empty;
    public int Order { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Detail { get; set; }
    public string? Error { get; set; }
    public string? AnalyticalPurpose { get; set; }
    public string? HypothesisId { get; set; }
    public List<string> EvidenceIds { get; set; } = new();
    public string? PresentationMode { get; set; }
}

public sealed class ChatMessageStepUpdateDto
{
    public Guid MessageId { get; set; }
    public ChatMessageStepDto Step { get; set; } = new();
}

internal sealed class MessageStepMetadata
{
    public int? Order { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string? Detail { get; init; }
    public string? AnalyticalPurpose { get; init; }
    public string? HypothesisId { get; init; }
    public List<string> EvidenceIds { get; init; } = new();
    public string? PresentationMode { get; init; }
}

public static class ChatMessageStepExtensions
{
    public static ChatMessageStepDto ToChatStepDto(this MessageStep step, int fallbackOrder = 0)
    {
        var metadata = ExtractMetadata(step);
        var order = metadata?.Order ?? fallbackOrder;
        var normalizedStatus = NormalizeStatus(step.Status);

        return new ChatMessageStepDto
        {
            Id = step.StepId,
            Order = order,
            Type = step.Type,
            Title = metadata?.Title ?? BuildFallbackTitle(step.Type, order),
            Description = metadata?.Description,
            Status = normalizedStatus,
            StartedAt = normalizedStatus == "Pending" ? null : step.StartedAt,
            CompletedAt = step.FinishedAt,
            Detail = metadata?.Detail,
            Error = step.Error,
            AnalyticalPurpose = metadata?.AnalyticalPurpose,
            HypothesisId = metadata?.HypothesisId,
            EvidenceIds = metadata?.EvidenceIds ?? new List<string>(),
            PresentationMode = metadata?.PresentationMode
        };
    }

    public static ChatMessageStepUpdateDto ToChatStepUpdateDto(this MessageStep step, Guid messageId, int fallbackOrder = 0)
    {
        return new ChatMessageStepUpdateDto
        {
            MessageId = messageId,
            Step = step.ToChatStepDto(fallbackOrder)
        };
    }

    public static string BuildArgsJsonWithMetadata(
        JsonElement args,
        int order,
        string title,
        string? description,
        string? detail = null,
        string? analyticalPurpose = null,
        string? hypothesisId = null,
        IEnumerable<string>? evidenceIds = null,
        string? presentationMode = null)
    {
        var argsObject = JsonSerializer.Deserialize<object?>(args.GetRawText());
        return BuildArgsJsonWithMetadata(
            argsObject,
            order,
            title,
            description,
            detail,
            analyticalPurpose,
            hypothesisId,
            evidenceIds,
            presentationMode);
    }

    public static string BuildArgsJsonWithMetadata(
        object? args,
        int order,
        string title,
        string? description,
        string? detail = null,
        string? analyticalPurpose = null,
        string? hypothesisId = null,
        IEnumerable<string>? evidenceIds = null,
        string? presentationMode = null)
    {
        return JsonSerializer.Serialize(new
        {
            metadata = new
            {
                order,
                title,
                description,
                detail,
                analyticalPurpose,
                hypothesisId,
                evidenceIds = evidenceIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                presentationMode
            },
            args
        });
    }

    private static MessageStepMetadata? ExtractMetadata(MessageStep step)
    {
        return ExtractMetadata(step.ArgsJson) ?? ExtractMetadata(step.OutputJson);
    }

    private static MessageStepMetadata? ExtractMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("metadata", out var metadataElement) ||
                metadataElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return new MessageStepMetadata
            {
                Order = metadataElement.TryGetProperty("order", out var orderElement) && orderElement.ValueKind == JsonValueKind.Number
                    ? orderElement.GetInt32()
                    : null,
                Title = metadataElement.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String
                    ? titleElement.GetString()
                    : null,
                Description = metadataElement.TryGetProperty("description", out var descriptionElement) && descriptionElement.ValueKind == JsonValueKind.String
                    ? descriptionElement.GetString()
                    : null,
                Detail = metadataElement.TryGetProperty("detail", out var detailElement) && detailElement.ValueKind == JsonValueKind.String
                    ? detailElement.GetString()
                    : null,
                AnalyticalPurpose = metadataElement.TryGetProperty("analyticalPurpose", out var analyticalPurposeElement) && analyticalPurposeElement.ValueKind == JsonValueKind.String
                    ? analyticalPurposeElement.GetString()
                    : null,
                HypothesisId = metadataElement.TryGetProperty("hypothesisId", out var hypothesisIdElement) && hypothesisIdElement.ValueKind == JsonValueKind.String
                    ? hypothesisIdElement.GetString()
                    : null,
                EvidenceIds = metadataElement.TryGetProperty("evidenceIds", out var evidenceIdsElement) && evidenceIdsElement.ValueKind == JsonValueKind.Array
                    ? evidenceIdsElement
                        .EnumerateArray()
                        .Where(element => element.ValueKind == JsonValueKind.String)
                        .Select(element => element.GetString())
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Select(value => value!)
                        .ToList()
                    : new List<string>(),
                PresentationMode = metadataElement.TryGetProperty("presentationMode", out var presentationModeElement) && presentationModeElement.ValueKind == JsonValueKind.String
                    ? presentationModeElement.GetString()
                    : null
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string NormalizeStatus(string status)
    {
        if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
            return "Success";

        return status switch
        {
            "Pending" => "Pending",
            "Running" => "Running",
            "Success" => "Success",
            "Failed" => "Failed",
            _ => status
        };
    }

    private static string BuildFallbackTitle(string type, int order)
    {
        return type switch
        {
            "Plan" => "Построение плана",
            "AnalyzeQuestion" => "Анализ запроса",
            "ClarifyOrAssume" => "Формирование допущений",
            "DefineMetric" => "Определение метрики",
            "ProfileData" => "Профилирование данных",
            "GenerateHypotheses" => "Формирование гипотез",
            "TestHypothesis" => "Проверка гипотезы",
            "CompareSegments" => "Сравнение сегментов",
            "InvestigateAnomaly" => "Исследование аномалии",
            "RootCauseAnalysis" => "Поиск причин",
            "ValidateFinding" => "Проверка вывода",
            "SynthesizeFindings" => "Синтез выводов",
            "ExecuteSql" => order > 0 ? $"Выполнение SQL-запроса #{order}" : "Выполнение SQL-запроса",
            "BuildChart" => "Построение графика",
            "Explain" => "Подготовка пояснения",
            "Summarize" => "Подготовка итогового вывода",
            "Answer" => "Формирование ответа",
            _ => order > 0 ? $"{type} #{order}" : type
        };
    }
}

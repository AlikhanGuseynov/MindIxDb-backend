using System.Text.Json;

namespace MindixDb.Application.DTOs;

public static class MessagePartMetadata
{
    public static JsonElement? Extract(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var metadata = new Dictionary<string, object?>();

            if (root.TryGetProperty("stepId", out var stepIdEl))
                metadata["stepId"] = ReadJsonValue(stepIdEl);

            if (root.TryGetProperty("title", out var titleEl))
                metadata["title"] = ReadJsonValue(titleEl);

            if (root.TryGetProperty("analyticalPurpose", out var analyticalPurposeEl))
                metadata["analyticalPurpose"] = ReadJsonValue(analyticalPurposeEl);

            if (root.TryGetProperty("hypothesisId", out var hypothesisIdEl))
                metadata["hypothesisId"] = ReadJsonValue(hypothesisIdEl);

            CopyIfPresent(root, metadata, "hypothesis");
            CopyIfPresent(root, metadata, "hypothesisStatus");
            CopyIfPresent(root, metadata, "evidence");
            CopyIfPresent(root, metadata, "caveats");
            CopyIfPresent(root, metadata, "contradictions");
            CopyIfPresent(root, metadata, "remainingUnknowns");
            CopyIfPresent(root, metadata, "confidence");
            CopyIfPresent(root, metadata, "confidenceScore");
            CopyIfPresent(root, metadata, "confidenceLevel");
            CopyIfPresent(root, metadata, "presentationMode");

            if (root.TryGetProperty("evidenceIds", out var evidenceIdsEl) &&
                evidenceIdsEl.ValueKind == JsonValueKind.Array)
            {
                metadata["evidenceIds"] = JsonSerializer.Deserialize<object>(evidenceIdsEl.GetRawText());
            }

            if (root.TryGetProperty("analyticalMetadata", out var analyticalMetadataEl) &&
                analyticalMetadataEl.ValueKind == JsonValueKind.Object)
            {
                metadata["analytical"] = JsonSerializer.Deserialize<object>(analyticalMetadataEl.GetRawText());
                CopyIfPresent(analyticalMetadataEl, metadata, "analyticalPurpose");
                CopyIfPresent(analyticalMetadataEl, metadata, "hypothesisId");
                CopyIfPresent(analyticalMetadataEl, metadata, "hypothesis");
                CopyIfPresent(analyticalMetadataEl, metadata, "hypothesisStatus");
                CopyIfPresent(analyticalMetadataEl, metadata, "evidence");
                CopyIfPresent(analyticalMetadataEl, metadata, "caveats");
                CopyIfPresent(analyticalMetadataEl, metadata, "contradictions");
                CopyIfPresent(analyticalMetadataEl, metadata, "remainingUnknowns");
                CopyIfPresent(analyticalMetadataEl, metadata, "confidenceScore");
                CopyIfPresent(analyticalMetadataEl, metadata, "confidenceLevel");
                CopyIfPresent(analyticalMetadataEl, metadata, "presentationMode");
            }

            if (root.TryGetProperty("presentation", out var presentationEl) &&
                presentationEl.ValueKind == JsonValueKind.Object)
            {
                metadata["presentation"] = JsonSerializer.Deserialize<object>(presentationEl.GetRawText());
            }

            if (metadata.Count == 0)
                return null;

            using var metadataDoc = JsonDocument.Parse(JsonSerializer.Serialize(metadata));
            return metadataDoc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static object? ReadJsonValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var longValue) ? longValue : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            JsonValueKind.Array => JsonSerializer.Deserialize<object>(element.GetRawText()),
            JsonValueKind.Object => JsonSerializer.Deserialize<object>(element.GetRawText()),
            _ => element.ToString()
        };
    }

    private static void CopyIfPresent(JsonElement root, Dictionary<string, object?> metadata, string propertyName)
    {
        if (root.TryGetProperty(propertyName, out var element))
            metadata[propertyName] = ReadJsonValue(element);
    }
}

public sealed record AnalyticalMessagePartMetadata(
    string StepId,
    string? AnalyticalPurpose,
    string? HypothesisId,
    string? Hypothesis,
    string? HypothesisStatus,
    IReadOnlyCollection<string> Evidence,
    IReadOnlyCollection<string> Caveats,
    IReadOnlyCollection<string> Contradictions,
    IReadOnlyCollection<string> RemainingUnknowns,
    double? InformationGain,
    double? ConfidenceScore,
    string ConfidenceLevel,
    double? ContradictionRisk,
    bool AnswerReady,
    string PresentationMode,
    MessagePartPresentationSnapshot Presentation);

public sealed record MessagePartPresentationSnapshot(
    string Role,
    string Visibility,
    string Group,
    string? StepId,
    string Reason);

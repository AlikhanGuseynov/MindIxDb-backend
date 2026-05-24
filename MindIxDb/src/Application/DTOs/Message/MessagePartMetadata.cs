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

            if (root.TryGetProperty("evidenceIds", out var evidenceIdsEl) &&
                evidenceIdsEl.ValueKind == JsonValueKind.Array)
            {
                metadata["evidenceIds"] = JsonSerializer.Deserialize<object>(evidenceIdsEl.GetRawText());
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
            _ => element.ToString()
        };
    }
}

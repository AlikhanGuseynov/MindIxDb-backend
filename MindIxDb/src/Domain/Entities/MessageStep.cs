using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace MindixDb.Domain.Entities;

public class MessageStep
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public string StepId { get; set; } = default!;
    public string Type { get; set; } = default!;
    public string? ArgsJson { get; set; }
    public string? OutputJson { get; set; }
    public string Status { get; set; } = "Pending"; // Pending|Running|Success|Failed
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Error { get; set; }

    public Message? Message { get; set; }

    [NotMapped]
    public string? MetadataJson => TryExtractMetadataJson();

    private string? TryExtractMetadataJson()
    {
        return ExtractMetadataFrom(ArgsJson) ?? ExtractMetadataFrom(OutputJson);
    }

    private static string? ExtractMetadataFrom(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            if (root.TryGetProperty("metadata", out var metadataEl))
                return metadataEl.GetRawText();

            if (root.TryGetProperty("observation", out var observationEl) && observationEl.ValueKind == JsonValueKind.Object)
                return observationEl.GetRawText();

            return null;
        }
        catch
        {
            return null;
        }
    }
}

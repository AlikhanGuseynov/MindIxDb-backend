using System.Text.Json.Serialization;

namespace MindIxDb.Application.Orchestration;

public sealed record FinalAnswerPresentationContext(
    [property: JsonPropertyName("hasVisibleStructuredArtifact")] bool HasVisibleStructuredArtifact,
    [property: JsonPropertyName("primaryArtifactKind")] string? PrimaryArtifactKind,
    [property: JsonPropertyName("userAskedForTable")] bool UserAskedForTable,
    [property: JsonPropertyName("userAskedForChart")] bool UserAskedForChart,
    [property: JsonPropertyName("chartBuildFailed")] bool ChartBuildFailed,
    [property: JsonPropertyName("hasVisibleFallbackArtifact")] bool HasVisibleFallbackArtifact,
    [property: JsonPropertyName("chartFailureReason")] string? ChartFailureReason)
{
    public static FinalAnswerPresentationContext None { get; } = new(false, null, false, false, false, false, null);
}

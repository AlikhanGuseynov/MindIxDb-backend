using System.Text.Json.Serialization;

namespace MindIxDb.Application.Orchestration;

public sealed record MessagePartPresentation(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("visibility")] string Visibility,
    [property: JsonPropertyName("group")] string Group,
    [property: JsonPropertyName("stepId")] string? StepId,
    [property: JsonPropertyName("reason")] string Reason)
{
    public static MessagePartPresentation CollapsedArtifact(string stepId, string reason) =>
        new("artifact", "collapsed", "steps", stepId, reason);

    public static MessagePartPresentation CollapsedTrace(string stepId, string reason) =>
        new("trace", "collapsed", "steps", stepId, reason);

    public static MessagePartPresentation CollapsedError(string stepId, string reason) =>
        new("error", "collapsed", "steps", stepId, reason);

    public static MessagePartPresentation VisibleArtifact(string stepId, string reason) =>
        new("artifact", "visible", "main", stepId, reason);

    public static MessagePartPresentation VisibleFinding(string stepId, string reason) =>
        new("finding", "visible", "main", stepId, reason);

    public static MessagePartPresentation Final(string stepId, string reason) =>
        new("final", "visible", "main", stepId, reason);
}

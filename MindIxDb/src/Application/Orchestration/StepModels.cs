using System.Text.Json;

namespace MindIxDb.Application.Orchestration;

public record Step(
    string Id,
    string Type,
    JsonElement Args,
    int Order = 0,
    string? Title = null,
    string? Description = null);

public record StepResult(string StepId, string Type, string? Text = null, object? Data = null);

public sealed class OrchestrationContext
{
    public long ProjectId { get; init; }
    public long DatabaseId { get; init; }
    public Guid UserId { get; init; }
    public int DefaultRowLimit { get; init; } = 200;
    public Dictionary<string, StepResult> Results { get; } = new();
}

public interface IActionHandler
{
    string Type { get; } // "ExecuteSql", "Explain", "Summarize"
    Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct);
}

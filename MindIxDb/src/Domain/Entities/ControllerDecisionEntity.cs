namespace MindIxDb.Domain.Entities;

public class ControllerDecisionEntity
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public string PlanId { get; set; } = string.Empty;
    public string? StepId { get; set; }
    public string Decision { get; set; } = string.Empty;
    public string ReasonsJson { get; set; } = string.Empty;
    public string ReplanOpsJson { get; set; } = string.Empty;
    public string? AskUserPayloadJson { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

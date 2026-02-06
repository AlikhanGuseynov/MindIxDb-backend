namespace MindIxDb.Domain.Entities;

public class PlanHistoryOpEntity
{
    public Guid Id { get; set; }
    public string PlanId { get; set; } = string.Empty;
    public int PlanVersionBefore { get; set; }
    public int PlanVersionAfter { get; set; }
    public string? TriggerStepId { get; set; }
    public string OpType { get; set; } = string.Empty;
    public string ReasonCode { get; set; } = string.Empty;
    public string ReasonText { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public string AppliedBy { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

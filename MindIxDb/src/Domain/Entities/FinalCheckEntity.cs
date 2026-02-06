namespace MindIxDb.Domain.Entities;

public class FinalCheckEntity
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public string PlanId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string CriteriaResultsJson { get; set; } = string.Empty;
    public string MissingCriteriaJson { get; set; } = string.Empty;
    public string BlockingReasonsJson { get; set; } = string.Empty;
    public string EvidenceDigestJson { get; set; } = string.Empty;
    public decimal CompletenessScore { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

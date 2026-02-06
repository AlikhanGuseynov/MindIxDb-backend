namespace MindIxDb.Domain.Entities;

public class AgentExecutionStateEntity
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public long ChatId { get; set; }
    public string StateJson { get; set; } = string.Empty;
    public string PlanId { get; set; } = string.Empty;
    public int PlanVersion { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

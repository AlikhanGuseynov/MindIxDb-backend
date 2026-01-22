public class IntegrationConnectSession
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public IntegrationProvider Provider { get; set; }
    public string Code { get; set; } = default!;
    public DateTime ExpiresAt { get; set; }
    public IntegrationConnectSessionStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string? MetadataJson { get; set; }
}

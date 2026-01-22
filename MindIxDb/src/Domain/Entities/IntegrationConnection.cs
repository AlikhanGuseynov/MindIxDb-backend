public class IntegrationConnection
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public IntegrationProvider Provider { get; set; }
    public string DisplayName { get; set; } = default!;
    public IntegrationConnectionStatus Status { get; set; }
    public bool IsEnabled { get; set; }
    public string TargetId { get; set; } = default!;
    public string? TargetMetaJson { get; set; }
    public DateTime? LastTestedAt { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Навигационные свойства
    public Project Project { get; set; } = default!;
}

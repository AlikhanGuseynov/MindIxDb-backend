public class IntegrationConnectionResDto
{
    public string Id { get; set; } = default!;
    public IntegrationProvider Provider { get; set; }
    public string DisplayName { get; set; } = default!;
    public IntegrationConnectionStatus Status { get; set; }
    public bool IsEnabled { get; set; }
    public DateTime? LastTestedAt { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
}

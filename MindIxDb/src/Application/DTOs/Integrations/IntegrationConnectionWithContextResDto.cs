public class IntegrationConnectionWithContextResDto
{
    public string Id { get; set; } = default!;
    public IntegrationProvider Provider { get; set; }
    public string DisplayName { get; set; } = default!;
    public IntegrationConnectionStatus Status { get; set; }
    public bool IsEnabled { get; set; }
    public DateTime? LastTestedAt { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }

    // Context information
    public string ProjectId { get; set; } = default!;
    public string ProjectName { get; set; } = default!;
    public string OrganizationId { get; set; } = default!;
    public string OrganizationName { get; set; } = default!;
}

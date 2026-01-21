public class ChatResDto
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string OrganizationId { get; set; } = string.Empty;
    public string? DatabaseId { get; set; }
    public string Name { get; set; } = string.Empty;
    public ChatAccessType AccessType { get; set; }
    public DateTime CreatedAt { get; set; }
}

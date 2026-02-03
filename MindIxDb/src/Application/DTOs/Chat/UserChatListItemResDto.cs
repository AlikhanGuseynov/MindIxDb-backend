public class UserChatListItemResDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ChatAccessType AccessType { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? DatabaseId { get; set; }
    public string OrganizationId { get; set; } = string.Empty;
    public string OrganizationName { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
}

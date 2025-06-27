public class OrganizationMemberResDto
{
    public Guid UserId { get; set; }
    public string Name { get; set; } = default!;
    public string Surname { get; set; } = default!;
    public string Role { get; set; } = default!;
    
    public string? AvatarUrl { get; set; }
}
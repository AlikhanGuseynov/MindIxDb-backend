using MindIxDb.Domain.Enums;

public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = null;
    public string Name { get; set; } = null;
    public string Surname { get; set; } = null;
    public string PasswordHash { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public string? AvatarUrl { get; set; }
    public ICollection<OrganizationMember> OrganizationMembers { get; set; }
}
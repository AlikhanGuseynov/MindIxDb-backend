public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = null;
    public string Name { get; set; } = null;
    public string Surname { get; set; } = null;
    public string PasswordHash { get; set; } = null!;
    public bool EmailConfirmed { get; set; }
    public DateTime? EmailConfirmedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? AvatarUrl { get; set; }
    public string? Timezone { get; set; }
    public string? Language { get; set; }
    public string? UiTheme { get; set; }
    public string? JobTitle { get; set; }
    public string? Company { get; set; }
    public string? Bio { get; set; }
    public ICollection<OrganizationMember> OrganizationMembers { get; set; }
}

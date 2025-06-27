using MindIxDb.Domain.Enums;

public class OrganizationMember
{
    public Guid UserId { get; set; }
    public User User { get; set; } = default!;

    public long OrganizationId { get; set; }
    public Organization Organization { get; set; } = default!;

    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

    public Guid? InvitedBy { get; set; }
    public User? InvitedByUser { get; set; }
    
    public UserRole Role { get; set; } = UserRole.Editor;


    // [Optional] — если используешь роли
    // public UserRole Role { get; set; } = UserRole.Viewer;
}
using MindIxDb.Domain.Enums;

namespace MindIxDb.Domain.Entities;

public class ProjectMember
{
    public long ProjectId { get; set; }
    public Guid UserId { get; set; }
    public UserRole Role { get; set; } = UserRole.Editor;

    public Project Project { get; set; } = default!;

    public User User { get; set; } = default!;
}
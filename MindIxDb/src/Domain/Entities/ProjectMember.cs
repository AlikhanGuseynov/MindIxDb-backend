using MindixDb.Domain.Enums;

namespace MindixDb.Domain.Entities;

public class ProjectMember
{
    public long ProjectId { get; set; }
    public Guid UserId { get; set; }
    public UserRole Role { get; set; } = UserRole.Editor;

    public Project Project { get; set; } = default!;

    public ICollection<ProjectMember> ProjectMembers { get; set; } = new List<ProjectMember>();

    public User User { get; set; } = default!;
}
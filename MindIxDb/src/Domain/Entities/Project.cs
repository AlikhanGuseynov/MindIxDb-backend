using MindIxDb.Domain.Entities;

public class Project
{
    public long Id { get; set; }
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public long OrganizationId { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    // Навигационные свойства
    public Organization Organization { get; set; } = default!;

    public ICollection<ProjectMember> ProjectMembers { get; set; } = new List<ProjectMember>();
    // public ICollection<Chat> Chats { get; set; } = new List<Chat>();
    // public ICollection<Database> Databases { get; set; } = new List<Database>();
}

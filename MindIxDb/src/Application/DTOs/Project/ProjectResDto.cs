
namespace MindIxDb.Application.DTOs;

public class ProjectResDto
{
    public string Id { get; set; }
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public string OrganizationId { get; set; }
    public List<ProjectMemberResDto> Members { get; set; } = new();
    
}
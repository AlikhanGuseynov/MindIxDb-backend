namespace MindIxDb.Application.DTOs;

public class ProjectResDto
{
    public long Id { get; set; }
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public long OrganizationId { get; set; }
}
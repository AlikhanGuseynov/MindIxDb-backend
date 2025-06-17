namespace MindixDb.Application.DTOs;

public class CreateProjectReqDto
{
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public long OrganizationId { get; set; }
}
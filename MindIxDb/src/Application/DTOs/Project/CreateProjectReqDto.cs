namespace MindIxDb.Application.DTOs;

public class CreateProjectReqDto
{
    public string Name { get; set; } = default!;
    public string? Description { get; set; }

    public string OrganizationHash { get; set; } = default!; 
}

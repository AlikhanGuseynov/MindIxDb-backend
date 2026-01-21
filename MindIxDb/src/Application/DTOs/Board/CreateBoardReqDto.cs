namespace MindIxDb.Application.DTOs;

public class CreateBoardReqDto
{
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
}

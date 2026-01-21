namespace MindIxDb.Application.DTOs;

public class BoardDetailsResDto
{
    public string Id { get; set; } = default!;
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public bool IsPublic { get; set; }
    public string? PublicToken { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<BoardWidgetResDto> PlacedWidgets { get; set; } = new();
}

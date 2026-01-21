namespace MindIxDb.Application.DTOs;

public class BoardWidgetResDto
{
    public string Id { get; set; } = default!;
    public BoardWidgetType Type { get; set; }
    public string? Title { get; set; }
    public bool IsPlaced { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public int? W { get; set; }
    public int? H { get; set; }
    public string? DataJson { get; set; }
    public string? TextHtml { get; set; }
    public Guid? SourceMessageId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

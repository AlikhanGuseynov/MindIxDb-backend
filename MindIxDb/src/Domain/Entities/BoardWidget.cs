public class BoardWidget
{
    public long Id { get; set; }
    public long BoardId { get; set; }
    public Board Board { get; set; } = null!;
    public BoardWidgetType Type { get; set; }
    public string? Title { get; set; }
    public string? DataJson { get; set; }
    public string? TextHtml { get; set; }
    public Guid? SourceMessageId { get; set; }
    public bool IsPlaced { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public int? W { get; set; }
    public int? H { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

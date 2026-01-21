public class Board
{
    public long Id { get; set; }
    public long OrganizationId { get; set; }
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public bool IsPublic { get; set; }
    public string? PublicToken { get; set; }

    public ICollection<BoardWidget> Widgets { get; set; } = new List<BoardWidget>();
}

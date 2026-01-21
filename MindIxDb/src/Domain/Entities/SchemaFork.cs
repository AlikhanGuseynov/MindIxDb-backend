public class SchemaFork
{
    public long Id { get; set; }
    public long DatabaseId { get; set; }
    public Guid UserId { get; set; }
    public int BasePublishedVersionNumber { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

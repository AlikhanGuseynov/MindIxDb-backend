public class SchemaLayoutPublished
{
    public long Id { get; set; }
    public long DatabaseId { get; set; }
    public string ViewportJson { get; set; }
    public string NodesJson { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }
}

public class SchemaLayoutDraft
{
    public long Id { get; set; }
    public long DatabaseId { get; set; }
    public Guid UserId { get; set; }
    public string ViewportJson { get; set; }
    public string NodesJson { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

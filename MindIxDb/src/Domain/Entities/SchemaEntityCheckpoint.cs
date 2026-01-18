public class SchemaEntityCheckpoint
{
    public long Id { get; set; }
    public long DatabaseId { get; set; }
    public int VersionNumber { get; set; }
    public string EntityType { get; set; }
    public long EntityId { get; set; }
    public string Field { get; set; }
    public string? ValueJson { get; set; }
}

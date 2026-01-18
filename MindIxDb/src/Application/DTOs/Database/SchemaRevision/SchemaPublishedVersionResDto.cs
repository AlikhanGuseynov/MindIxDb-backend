public class SchemaPublishedVersionResDto
{
    public long Id { get; set; }
    public long DatabaseId { get; set; }
    public int VersionNumber { get; set; }
    public Guid PublishedByUserId { get; set; }
    public DateTime PublishedAtUtc { get; set; }
    public string? Comment { get; set; }
}

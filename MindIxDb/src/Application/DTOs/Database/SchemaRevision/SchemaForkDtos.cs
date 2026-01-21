public class SaveDraftToForkReqDto
{
    public string? Comment { get; set; }
}

public class SchemaForkResDto
{
    public long Id { get; set; }
    public long DatabaseId { get; set; }
    public Guid UserId { get; set; }
    public int BasePublishedVersionNumber { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

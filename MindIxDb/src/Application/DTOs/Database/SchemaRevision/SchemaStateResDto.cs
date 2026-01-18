public class SchemaStateResDto
{
    public string Mode { get; set; }
    public int GlobalVersionNumber { get; set; }
    public ForkInfoDto Fork { get; set; }
    public DraftInfoDto Draft { get; set; }
    public IReadOnlyList<TableSchemaDto> Schema { get; set; }
    public ViewportDto Viewport { get; set; }
    public IReadOnlyList<NodePosDto> Nodes { get; set; }
    public bool UserDraftLayoutExists { get; set; }
}

public class ForkInfoDto
{
    public bool Exists { get; set; }
    public int? BaseVersionNumber { get; set; }
    public bool? IsOutdated { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

public class DraftInfoDto
{
    public int? BaseVersionNumber { get; set; }
    public bool? IsOutdated { get; set; }
    public bool HasChanges { get; set; }
}

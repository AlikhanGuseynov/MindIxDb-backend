using MindIxDb.Domain.Enums;

public class SchemaChange
{
    public long Id { get; set; }
    public long DatabaseId { get; set; }
    public Guid UserId { get; set; }
    public SchemaChangeScope? Scope { get; set; }
    public long? ForkId { get; set; }
    public int? BasePublishedVersionNumber { get; set; }
    public SchemaChangeTargetType TargetType { get; set; }
    public string TargetKey { get; set; }
    public string? TableName { get; set; }
    public string? ColumnName { get; set; }
    public SchemaChangeProperty Property { get; set; }
    public string? OldValueJson { get; set; }
    public string? NewValueJson { get; set; }
    public bool IsPublished { get; set; }
    public int? PublishedVersionNumber { get; set; }
    public bool IsCanceled { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

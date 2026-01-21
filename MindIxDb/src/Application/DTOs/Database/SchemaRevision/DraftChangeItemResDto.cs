using MindIxDb.Domain.Enums;

public class DraftChangeItemResDto
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedByUserId { get; set; }
    public SchemaChangeTargetType TargetType { get; set; }
    public long? TableId { get; set; }
    public long? ColumnId { get; set; }
    public string? TableName { get; set; }
    public string? ColumnName { get; set; }
    public SchemaChangeProperty Property { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public ReferenceChangeDto? Reference { get; set; }
}

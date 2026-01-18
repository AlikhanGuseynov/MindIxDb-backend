using MindIxDb.Domain.Enums;

public class AddSchemaChangeReqDto
{
    public SchemaChangeTargetType TargetType { get; set; }
    public long TableId { get; set; }
    public long? ColumnId { get; set; }
    public SchemaChangeProperty Property { get; set; }
    public string? NewValue { get; set; }
    public ReferenceChangeDto? Reference { get; set; }
}

public class ReferenceChangeDto
{
    public long? ReferenceTableId { get; set; }
    public long? ReferenceColumnId { get; set; }
}

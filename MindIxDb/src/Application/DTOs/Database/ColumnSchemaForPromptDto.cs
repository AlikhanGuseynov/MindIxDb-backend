public class ColumnSchemaForPromptDto
{
    public long Id { get; set; } // берётся из pg_class.oid
    public string Name { get; set; }
    public string? DisplayName { get; set; }
    public string Type { get; set; }
    public string? Description { get; set; }
    public bool IsPrimaryKey { get; set; }
    public bool IsForeignKey { get; set; }

    public string? ReferenceTableName { get; set; }
    public string? ReferenceColumnName { get; set; }
}

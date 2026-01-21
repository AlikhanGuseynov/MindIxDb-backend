public class ColumnSchemaDto
{
    public long Id { get; set; } // берётся из pg_class.oid
    public string Name { get; set; }
    public string? DisplayName { get; set; }
    public string Type { get; set; }
    public string? Description { get; set; }
    public bool IsPrimaryKey { get; set; }
    public bool IsForeignKey { get; set; }

    public int? ReferenceTableId { get; set; } // table_users
    public int? ReferenceColumnId { get; set; } // col_users_id
}

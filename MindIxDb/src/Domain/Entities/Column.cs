public class Column
{
    public long Id { get; set; }
    public long TableId { get; set; }
    public string Name { get; set; }
    public string? DisplayName { get; set; }
    public string Type { get; set; }
    public string? Description { get; set; }
    public bool IsPrimaryKey { get; set; }
    public bool IsForeignKey { get; set; }

    public int? ReferenceTableId { get; set; }
    public int? ReferenceColumnId { get; set; }

    public Table Table { get; set; }
}

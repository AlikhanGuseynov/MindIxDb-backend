public class Column
{
    public long Id { get; set; }
    public long TableId { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public string? Description { get; set; }
    public bool IsPrimaryKey { get; set; }
    public bool IsForeignKey { get; set; }

    public string? ReferenceTable { get; set; }
    public string? ReferenceColumn { get; set; }

    public Table Table { get; set; }
}
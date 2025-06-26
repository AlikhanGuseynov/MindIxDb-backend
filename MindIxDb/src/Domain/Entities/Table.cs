public class Table
{
    public long Id { get; set; }

    public long DatabaseId { get; set; }
    public Database Database { get; set; }

    public string Name { get; set; } // system name: "orders"
    public string? DisplayName { get; set; } // user-friendly name
    public string? Description { get; set; }

    public ICollection<Column> Columns { get; set; } = new List<Column>();
    
}
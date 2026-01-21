public class TableSchemaDto
{
    public long Id { get; set; }
    public string Name { get; set; }
    public string? DisplayName { get; set; }
    public string? Description { get; set; }
    public TableUiDto? Ui { get; set; }
    public List<ColumnSchemaDto> Columns { get; set; }
}

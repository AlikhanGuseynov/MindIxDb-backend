public class TableSchemaForPromptDto
{
    public long Id { get; set; }
    public string Name { get; set; }
    public string? DisplayName { get; set; }
    public string? Description { get; set; }
    public List<ColumnSchemaForPromptDto> Columns { get; set; }
}
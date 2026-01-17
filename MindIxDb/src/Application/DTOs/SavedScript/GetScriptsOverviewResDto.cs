public class ScriptOverviewItemResDto
{
    public string Id { get; set; } = null!;
    public string ProjectId { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public SavedScriptVisibility Visibility { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastExecutedAt { get; set; }
    public string ProjectName { get; set; } = null!;
}

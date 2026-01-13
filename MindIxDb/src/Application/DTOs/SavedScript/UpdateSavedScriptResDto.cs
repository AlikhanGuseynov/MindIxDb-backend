public class UpdateSavedScriptResDto
{
    public string Id { get; set; } = null!;
    public string ProjectId { get; set; } = null!;
    public string DatabaseId { get; set; } = null!;
    public string SqlText { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public SavedScriptVisibility Visibility { get; set; }
    public List<string>? Tags { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastExecutedAt { get; set; }
}

public class CreateSavedScriptReqDto
{
    public string DatabaseId { get; set; } = null!;
    public string SqlText { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public SavedScriptVisibility Visibility { get; set; } = SavedScriptVisibility.Private;
    public List<string>? Tags { get; set; }
}

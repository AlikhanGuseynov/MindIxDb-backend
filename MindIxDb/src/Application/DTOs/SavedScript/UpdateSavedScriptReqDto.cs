public class UpdateSavedScriptReqDto
{
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public SavedScriptVisibility Visibility { get; set; }
    public List<string>? Tags { get; set; }
}

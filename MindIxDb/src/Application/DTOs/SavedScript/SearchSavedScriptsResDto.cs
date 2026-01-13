public class SearchSavedScriptsResDto
{
    public List<SavedScriptSearchItemResDto> Items { get; set; } = new();
}

public class SavedScriptSearchItemResDto
{
    public string Id { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public SavedScriptVisibility Visibility { get; set; }
}

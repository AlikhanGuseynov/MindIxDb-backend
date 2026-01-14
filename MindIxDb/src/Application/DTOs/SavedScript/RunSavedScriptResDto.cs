public class RunSavedScriptResDto
{
    public string ScriptId { get; set; } = null!;
    public string ProjectId { get; set; } = null!;
    public string DatabaseId { get; set; } = null!;
    public string Name { get; set; } = null!;
    public SavedScriptVisibility Visibility { get; set; }
    public List<SavedScriptTableColumnResDto> Columns { get; set; } = new();
    public SavedScriptTableRefResDto TableRef { get; set; } = null!;
}

public class SavedScriptTableRefResDto
{
    public Guid ResultId { get; set; }
    public List<object?[]> Preview { get; set; } = new();
    public int PreviewLimit { get; set; }
    public int RowCount { get; set; }
    public bool Truncated { get; set; }
}

public class SavedScriptTableColumnResDto
{
    public string Name { get; set; } = null!;
    public string Type { get; set; } = null!;
}

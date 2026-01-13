public class ShareSavedScriptResDto
{
    public string ScriptId { get; set; } = null!;
    public List<SavedScriptShareResDto> SharedUsers { get; set; } = new();
}

public class SavedScriptShareResDto
{
    public Guid UserId { get; set; }
    public SavedScriptAccessLevel AccessLevel { get; set; }
}

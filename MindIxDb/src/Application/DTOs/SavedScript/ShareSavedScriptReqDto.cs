public class ShareSavedScriptReqDto
{
    public List<SavedScriptShareUserReqDto> AddUsers { get; set; } = new();
    public List<Guid> RemoveUsers { get; set; } = new();
}

public class SavedScriptShareUserReqDto
{
    public Guid UserId { get; set; }
    public SavedScriptAccessLevel AccessLevel { get; set; } = SavedScriptAccessLevel.View;
}

public class SavedScriptShare
{
    public long SavedScriptId { get; set; }
    public SavedScript SavedScript { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public SavedScriptAccessLevel AccessLevel { get; set; } = SavedScriptAccessLevel.View;
}

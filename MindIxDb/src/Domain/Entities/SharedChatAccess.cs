public class SharedChatAccess
{
    public long ChatId { get; set; }
    public Chat Chat { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public ChatRole Role { get; set; } = ChatRole.Viewer;
}
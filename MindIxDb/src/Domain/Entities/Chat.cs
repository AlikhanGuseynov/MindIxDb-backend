public class Chat
{
    public long Id { get; set; }

    public long ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public Guid OwnerId { get; set; }
    public User Owner { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public ChatAccessType AccessType { get; set; } = ChatAccessType.Private;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<Message> Messages { get; set; } = new();
    public List<SharedChatAccess> SharedWith { get; set; } = new();


    public long? DatabaseId { get; set; }
    public Database? Database { get; set; }
}
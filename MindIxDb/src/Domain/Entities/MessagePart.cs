namespace MindixDb.Domain.Entities;

public class MessagePart
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;

    public int Order { get; set; } 
    public string Type { get; set; } = default!; 
    public string PayloadJson { get; set; } = default!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
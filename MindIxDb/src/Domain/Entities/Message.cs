using MindixDb.Domain.Entities;

public class Message
{
    public Guid Id { get; set; }

    public long ChatId { get; set; }
    public Chat Chat { get; set; } = null!;

    public Guid SenderId { get; set; }
    public User Sender { get; set; }

    public string? Question { get; set; }
    public string? Answer { get; set; }
    public string? Query { get; set; }

    public string? Explanation { get; set; }
    public string? AiAnswer { get; set; }
    public string? TableData { get; set; }
    public MessageStatus Status { get; set; } // 👈 новое поле
    public string? ErrorMessage { get; set; } // 👈 опционально

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<MessageStep> Steps { get; set; } = new List<MessageStep>();
    
    public ICollection<MessagePart> Parts { get; set; } = new List<MessagePart>();

}
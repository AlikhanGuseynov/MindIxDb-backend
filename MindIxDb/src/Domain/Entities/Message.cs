public class Message
{
    public long Id { get; set; }

    public long ChatId { get; set; }
    public Chat Chat { get; set; } = null!;

    public long? SenderId { get; set; }
    public User? Sender { get; set; }

    public string Question { get; set; } = string.Empty;
    public string? Answer { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
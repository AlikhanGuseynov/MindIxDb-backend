public class ChatSummary
{
    public long ChatId { get; set; }
    public Chat Chat { get; set; } = null!;
    public string SummaryText { get; set; } = string.Empty;
    public DateTime? UpToMessageCreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

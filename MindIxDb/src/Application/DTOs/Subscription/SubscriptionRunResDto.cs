public class SubscriptionRunResDto
{
    public long Id { get; set; }
    public string SubscriptionId { get; set; } = null!;
    public DateTime StartedAtUtc { get; set; }
    public DateTime? FinishedAtUtc { get; set; }
    public SubscriptionRunStatus Status { get; set; }
    public int? Rows { get; set; }
    public string? ResultHash { get; set; }
    public string? Error { get; set; }
    public SubscriptionRunSentAs? SentAs { get; set; }
}

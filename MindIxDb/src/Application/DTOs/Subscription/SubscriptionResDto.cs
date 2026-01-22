public class SubscriptionResDto
{
    public string Id { get; set; } = null!;
    public string ProjectId { get; set; } = null!;
    public string DatabaseId { get; set; } = null!;
    public string TelegramConnectionId { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string SqlText { get; set; } = null!;
    public SubscriptionScheduleType ScheduleType { get; set; }
    public int? IntervalMinutes { get; set; }
    public int? TimeOfDayMinutes { get; set; }
    public int? DayOfWeek { get; set; }
    public string Timezone { get; set; } = null!;
    public bool IsEnabled { get; set; }
    public bool DedupEnabled { get; set; }
    public DateTime? LastRunAtUtc { get; set; }
    public DateTime? NextRunAtUtc { get; set; }
    public SubscriptionRunStatus? LastRunStatus { get; set; }
    public int? LastRunRows { get; set; }
    public string? LastRunError { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

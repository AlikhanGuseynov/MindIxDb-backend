public class Subscription
{
    public long Id { get; set; }

    public long ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public Guid CreatedByUserId { get; set; }
    public User CreatedByUser { get; set; } = null!;

    public long DatabaseId { get; set; }
    public Database Database { get; set; } = null!;

    public long TelegramConnectionId { get; set; }
    public TelegramConnection TelegramConnection { get; set; } = null!;

    public string Name { get; set; } = default!;
    public string SqlText { get; set; } = default!;

    public SubscriptionScheduleType ScheduleType { get; set; }
    public int? IntervalMinutes { get; set; }
    public int? TimeOfDayMinutes { get; set; }
    public int? DayOfWeek { get; set; }
    public string Timezone { get; set; } = default!;

    public bool IsEnabled { get; set; }
    public bool DedupEnabled { get; set; }

    public DateTime? LastRunAtUtc { get; set; }
    public DateTime? NextRunAtUtc { get; set; }
    public string? LastResultHash { get; set; }

    public DateTime? LockedUntilUtc { get; set; }
    public string? LockedBy { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<SubscriptionRun> Runs { get; set; } = new();
}

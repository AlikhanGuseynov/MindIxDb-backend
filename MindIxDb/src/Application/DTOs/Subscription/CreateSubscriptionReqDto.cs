public class CreateSubscriptionReqDto
{
    public string Name { get; set; } = null!;
    public string SqlText { get; set; } = null!;
    public string DatabaseId { get; set; } = null!;
    public string TelegramConnectionId { get; set; } = null!;
    public SubscriptionScheduleType ScheduleType { get; set; }
    public int? IntervalMinutes { get; set; }
    public int? TimeOfDayMinutes { get; set; }
    public int? DayOfWeek { get; set; }
    public string? Timezone { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool DedupEnabled { get; set; } = true;
}

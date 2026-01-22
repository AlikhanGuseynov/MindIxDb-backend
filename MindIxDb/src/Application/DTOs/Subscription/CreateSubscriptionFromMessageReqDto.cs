public class CreateSubscriptionFromMessageReqDto
{
    public string MessageId { get; set; } = null!;
    public string? Name { get; set; }
    public string TelegramConnectionId { get; set; } = null!;
    public string? DatabaseId { get; set; }
    public SubscriptionScheduleType ScheduleType { get; set; }
    public int? IntervalMinutes { get; set; }
    public int? TimeOfDayMinutes { get; set; }
    public int? DayOfWeek { get; set; }
    public string? Timezone { get; set; }
    public bool? IsEnabled { get; set; }
    public bool? DedupEnabled { get; set; }
}

public class SubscriptionScheduleCalculator : ISubscriptionScheduleCalculator
{
    public DateTime CalculateNextRunUtc(Subscription subscription, DateTime? fromUtc = null)
    {
        var nowUtc = fromUtc ?? DateTime.UtcNow;

        return subscription.ScheduleType switch
        {
            SubscriptionScheduleType.IntervalMinutes => CalculateInterval(subscription, nowUtc),
            SubscriptionScheduleType.DailyAt => CalculateDailyAt(subscription, nowUtc),
            SubscriptionScheduleType.WeeklyAt => CalculateWeeklyAt(subscription, nowUtc),
            _ => nowUtc.AddMinutes(5)
        };
    }

    private static DateTime CalculateInterval(Subscription subscription, DateTime nowUtc)
    {
        var minutes = subscription.IntervalMinutes ?? 5;
        var baseUtc = subscription.LastRunAtUtc ?? nowUtc;
        return baseUtc.AddMinutes(minutes);
    }

    private static DateTime CalculateDailyAt(Subscription subscription, DateTime nowUtc)
    {
        var timezone = ResolveTimezone(subscription.Timezone);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timezone);
        var minutes = subscription.TimeOfDayMinutes ?? 0;
        var target = localNow.Date.AddMinutes(minutes);
        if (target <= localNow)
            target = target.AddDays(1);
        return TimeZoneInfo.ConvertTimeToUtc(target, timezone);
    }

    private static DateTime CalculateWeeklyAt(Subscription subscription, DateTime nowUtc)
    {
        var timezone = ResolveTimezone(subscription.Timezone);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timezone);
        var minutes = subscription.TimeOfDayMinutes ?? 0;
        var targetDay = subscription.DayOfWeek ?? 0;
        var currentDay = (int)localNow.DayOfWeek;
        var daysUntil = (targetDay - currentDay + 7) % 7;
        var target = localNow.Date.AddDays(daysUntil).AddMinutes(minutes);
        if (target <= localNow)
            target = target.AddDays(7);
        return TimeZoneInfo.ConvertTimeToUtc(target, timezone);
    }

    private static TimeZoneInfo ResolveTimezone(string timezone)
    {
        return TimeZoneInfo.FindSystemTimeZoneById(timezone);
    }
}

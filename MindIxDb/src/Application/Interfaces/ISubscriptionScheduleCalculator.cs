public interface ISubscriptionScheduleCalculator
{
    DateTime CalculateNextRunUtc(Subscription subscription, DateTime? fromUtc = null);
}

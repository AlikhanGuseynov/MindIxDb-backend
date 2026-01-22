public interface ISubscriptionRunner
{
    Task<SubscriptionRun> RunAsync(Subscription subscription, bool isTest, CancellationToken cancellationToken);
}

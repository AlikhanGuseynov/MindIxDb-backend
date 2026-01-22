public interface ISubscriptionClaimService
{
    Task<List<Subscription>> ClaimDueAsync(DateTime nowUtc, int limit, string instanceId, TimeSpan lockDuration, CancellationToken cancellationToken);
}

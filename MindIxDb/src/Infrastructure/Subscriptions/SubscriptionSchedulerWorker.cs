using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using mindixdb.Infrastructure.DbContexts;

public class SubscriptionSchedulerWorker : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(2);
    private const int BatchSize = 25;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly string _instanceId;

    public SubscriptionSchedulerWorker(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        _instanceId = $"{Environment.MachineName}-{Environment.ProcessId}";
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessAsync(stoppingToken);
            }
            catch
            {
                // ignore loop errors in MVP
            }

            await Task.Delay(PollInterval, stoppingToken);
        }
    }

    private async Task ProcessAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var runner = scope.ServiceProvider.GetRequiredService<ISubscriptionRunner>();
        var claimService = scope.ServiceProvider.GetRequiredService<ISubscriptionClaimService>();
        var scheduleCalculator = scope.ServiceProvider.GetRequiredService<ISubscriptionScheduleCalculator>();

        var nowUtc = DateTime.UtcNow;
        var subscriptions = await claimService.ClaimDueAsync(nowUtc, BatchSize, _instanceId, LockDuration, cancellationToken);

        foreach (var subscription in subscriptions)
        {
            var tracked = await db.Subscriptions
                .Include(s => s.Database)
                .FirstOrDefaultAsync(s => s.Id == subscription.Id, cancellationToken);

            if (tracked == null)
                continue;

            try
            {
                await runner.RunAsync(tracked, false, cancellationToken);
            }
            catch
            {
                // runner already handles history
            }

            tracked.LastRunAtUtc ??= nowUtc;
            tracked.NextRunAtUtc = tracked.IsEnabled
                ? scheduleCalculator.CalculateNextRunUtc(tracked, DateTime.UtcNow)
                : null;
            tracked.LockedUntilUtc = null;
            tracked.LockedBy = null;
            tracked.UpdatedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(cancellationToken);
        }
    }
}

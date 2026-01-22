public interface ISubscriptionQueryExecutor
{
    Task<string> ExecuteAsync(Database database, string sql, CancellationToken cancellationToken);
}

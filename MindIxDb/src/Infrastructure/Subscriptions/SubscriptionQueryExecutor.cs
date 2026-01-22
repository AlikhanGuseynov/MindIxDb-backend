using mindixdb.Infrastructure.SqlEngines;

public class SubscriptionQueryExecutor : ISubscriptionQueryExecutor
{
    private readonly SqlExecutorFactory _factory;

    public SubscriptionQueryExecutor(SqlExecutorFactory factory)
    {
        _factory = factory;
    }

    public Task<string> ExecuteAsync(Database database, string sql, CancellationToken cancellationToken)
    {
        var executor = _factory.GetExecutor(database.Type);
        return executor.ExecuteAsync(database.Id, sql);
    }
}

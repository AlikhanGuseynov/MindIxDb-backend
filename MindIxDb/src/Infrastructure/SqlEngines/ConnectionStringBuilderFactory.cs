public class ConnectionStringBuilderFactory : IConnectionStringBuilderFactory
{
    private readonly IServiceProvider _provider;

    public ConnectionStringBuilderFactory(IServiceProvider provider)
    {
        _provider = provider;
    }

    public IConnectionStringBuilder GetBuilder(DatabaseType type)
    {
        return type switch
        {
            DatabaseType.PostgreSql => _provider.GetRequiredService<PostgresConnectionStringBuilder>(),
            _ => throw new NotSupportedException("Тип СУБД не поддерживается")
        };
    }

    public IQueryEngine GetEngine(DatabaseType type)
    {
        return type switch
        {
            DatabaseType.PostgreSql => _provider.GetRequiredService<PostgresQueryEngine>(),
            _ => throw new NotSupportedException("Тип СУБД не поддерживается")
        };
    }
}
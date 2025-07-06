public class SqlExecutorFactory
{
    private readonly IServiceProvider _provider;

    public SqlExecutorFactory(IServiceProvider provider)
    {
        _provider = provider;
    }

    public ISqlExecutor GetExecutor(DatabaseType type)
    {
        return type switch
        {
            DatabaseType.PostgreSql => _provider.GetRequiredService<PostgresExecutor>(),
            // DatabaseType.MySql => _provider.GetRequiredService<MySqlExecutor>(),
            _ => throw new NotSupportedException("Тип базы не поддерживается")
        };
    }
}
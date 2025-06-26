using MindixDb.Infrastructure.SqlEngines;

public class SchemaReaderFactory : ISchemaReaderFactory
{
    private readonly IServiceProvider _provider;

    public SchemaReaderFactory(IServiceProvider provider)
    {
        _provider = provider;
    }

    public ISchemaReader GetReader(DatabaseType type)
    {
        return type switch
        {
            DatabaseType.PostgreSql => _provider.GetRequiredService<PostgresSchemaReader>()
        };
    }
}
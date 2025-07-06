public interface IConnectionStringBuilderFactory
{
    IConnectionStringBuilder GetBuilder(DatabaseType type);
    IQueryEngine GetEngine(DatabaseType type);
}
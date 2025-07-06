public interface ISqlExecutor
{
    Task<string> ExecuteAsync(long databaseId, string sql); 
}
public interface IQueryEngine
{
    Task<string> ExecuteQueryAsync(string connectionString, string sql);
}
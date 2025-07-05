public interface IDatabaseService
{
    Task<DatabaseResDto> CreateAsync(long projectId, CreateDatabaseReqDto dto, Guid userId);
    Task<IEnumerable<DatabaseResDto>> GetAllAsync(long projectId, Guid userId);
    Task<DatabaseResDto> GetAsync(long projectId, long databaseId, Guid userId);
    Task UpdateAsync(long projectId, long databaseId, UpdateDatabaseReqDto dto, Guid userId);
    Task DeleteAsync(long projectId, long databaseId, Guid userId);
    Task<bool> TestConnectionAsync(CreateDatabaseReqDto dto);
    Task<List<TableSchemaDto>> GetSchemaAsync(long projectId, long databaseId, Guid userId);
    Task<List<TableSchemaForPromptDto>> GetSchemaForPromptAsync(long projectId, long databaseId, Guid userId);
}
public interface ISchemaRevisionService
{
    Task<IReadOnlyList<TableSchemaDto>> GetPublishedSchemaAsync(long projectId, long databaseId, Guid userId);
    Task<IReadOnlyList<TableSchemaDto>> GetDraftSchemaAsync(long projectId, long databaseId, Guid userId);
    Task<SchemaChangeResDto> AddDraftChangeAsync(long projectId, long databaseId, Guid userId, AddSchemaChangeReqDto req);
    Task RestoreDraftToChangeAsync(long projectId, long databaseId, Guid userId, long targetChangeId);
    Task<SchemaPublishedVersionResDto> PublishAsync(long projectId, long databaseId, Guid userId, PublishSchemaReqDto req);
    Task<IReadOnlyList<SchemaPublishedVersionResDto>> GetVersionsAsync(long projectId, long databaseId, Guid userId);
    Task RestorePublishedVersionAsync(long projectId, long databaseId, Guid userId, int versionNumber, string? comment);
}

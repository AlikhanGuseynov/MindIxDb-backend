public interface ISchemaRevisionService
{
    Task<IReadOnlyList<TableSchemaDto>> GetPublishedSchemaAsync(long projectId, long databaseId, Guid userId);
    Task<IReadOnlyList<TableSchemaDto>> GetDraftSchemaAsync(long projectId, long databaseId, Guid userId);
    Task<IReadOnlyList<TableSchemaDto>> GetForkSchemaAsync(long projectId, long databaseId, Guid userId);
    Task<SchemaStateResDto> GetSchemaStateAsync(long projectId, long databaseId, Guid userId, string mode);
    Task<SchemaForkResDto> SaveDraftToForkAsync(long projectId, long databaseId, Guid userId, SaveDraftToForkReqDto req);
    Task UpsertDraftLayoutAsync(long projectId, long databaseId, Guid userId, UpsertLayoutReqDto req);
    Task<LayoutDto> GetPublishedLayoutAsync(long projectId, long databaseId, Guid userId);
    Task<LayoutDto> GetDraftLayoutAsync(long projectId, long databaseId, Guid userId);
    Task<List<TableSchemaForPromptDto>> GetSchemaForPromptAsync(long projectId, long databaseId, Guid userId);
    Task<SchemaChangeResDto> AddDraftChangeAsync(long projectId, long databaseId, Guid userId, AddSchemaChangeReqDto req);
    Task RestoreDraftToChangeAsync(long projectId, long databaseId, Guid userId, long targetChangeId);
    Task<SchemaPublishedVersionResDto> PublishAsync(long projectId, long databaseId, Guid userId, PublishSchemaReqDto req);
    Task<IReadOnlyList<SchemaPublishedVersionResDto>> GetVersionsAsync(long projectId, long databaseId, Guid userId);
    Task RestorePublishedVersionAsync(long projectId, long databaseId, Guid userId, int versionNumber, string? comment);
}

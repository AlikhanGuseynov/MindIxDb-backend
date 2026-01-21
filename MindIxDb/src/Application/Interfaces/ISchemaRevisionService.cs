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
    Task<SchemaChangeResDto?> UpdateDraftTableAsync(long projectId, long databaseId, Guid userId, long tableId, UpdateDraftTableReqDto req);
    Task<SchemaChangeResDto?> UpdateDraftColumnAsync(long projectId, long databaseId, Guid userId, long tableId, long columnId, UpdateDraftColumnReqDto req);
    Task<SchemaChangeResDto> AddDraftColumnReferenceAsync(long projectId, long databaseId, Guid userId, long tableId, long columnId, AddColumnReferenceReqDto req);
    Task<SchemaChangeResDto> RemoveDraftColumnReferenceAsync(long projectId, long databaseId, Guid userId, long tableId, long columnId);
    Task RestoreDraftToChangeAsync(long projectId, long databaseId, Guid userId, long targetChangeId);
    Task<IReadOnlyList<DraftChangeItemResDto>> GetDraftChangesAsync(
        long projectId,
        long databaseId,
        Guid userId,
        int limit,
        int offset,
        string order,
        DateTime? from,
        DateTime? to);
    Task<SchemaPublishedVersionResDto> PublishAsync(long projectId, long databaseId, Guid userId, PublishSchemaReqDto req);
    Task<IReadOnlyList<SchemaPublishedVersionResDto>> GetVersionsAsync(long projectId, long databaseId, Guid userId);
    Task RestorePublishedVersionAsync(long projectId, long databaseId, Guid userId, int versionNumber, string? comment);
}

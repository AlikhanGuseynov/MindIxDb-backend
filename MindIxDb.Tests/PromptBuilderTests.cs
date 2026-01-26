using Xunit;

public class PromptBuilderTests
{
    [Fact]
    public void BuildOrchestrationPrompt_IncludesSummaryBlock()
    {
        var builder = new PromptBuilder(new StubSchemaRevisionService());
        var prompt = builder.BuildOrchestrationPrompt(
            "Какой план?",
            "intro",
            "schema",
            "rules",
            "краткий контекст"
        );

        Assert.Contains("Контекст диалога (кратко):", prompt);
        Assert.Contains("краткий контекст", prompt);
    }

    [Fact]
    public void BuildOrchestrationPrompt_OmitsSummaryBlockWhenEmpty()
    {
        var builder = new PromptBuilder(new StubSchemaRevisionService());
        var prompt = builder.BuildOrchestrationPrompt(
            "Какой план?",
            "intro",
            "schema",
            "rules",
            string.Empty
        );

        Assert.DoesNotContain("Контекст диалога (кратко):", prompt);
    }
}

internal sealed class StubSchemaRevisionService : ISchemaRevisionService
{
    public Task<IReadOnlyList<TableSchemaDto>> GetPublishedSchemaAsync(long projectId, long databaseId, Guid userId)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<TableSchemaDto>> GetDraftSchemaAsync(long projectId, long databaseId, Guid userId)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<TableSchemaDto>> GetForkSchemaAsync(long projectId, long databaseId, Guid userId)
        => throw new NotImplementedException();

    public Task<SchemaStateResDto> GetSchemaStateAsync(long projectId, long databaseId, Guid userId, string mode)
        => throw new NotImplementedException();

    public Task<SchemaForkResDto> SaveDraftToForkAsync(long projectId, long databaseId, Guid userId,
        SaveDraftToForkReqDto req)
        => throw new NotImplementedException();

    public Task UpsertDraftLayoutAsync(long projectId, long databaseId, Guid userId, UpsertLayoutReqDto req)
        => throw new NotImplementedException();

    public Task<LayoutDto> GetPublishedLayoutAsync(long projectId, long databaseId, Guid userId)
        => throw new NotImplementedException();

    public Task<LayoutDto> GetDraftLayoutAsync(long projectId, long databaseId, Guid userId)
        => throw new NotImplementedException();

    public Task<List<TableSchemaForPromptDto>> GetSchemaForPromptAsync(long projectId, long databaseId, Guid userId)
        => throw new NotImplementedException();

    public Task<SchemaChangeResDto?> UpdateDraftTableAsync(long projectId, long databaseId, Guid userId, long tableId,
        UpdateDraftTableReqDto req)
        => throw new NotImplementedException();

    public Task<SchemaChangeResDto?> UpdateDraftColumnAsync(long projectId, long databaseId, Guid userId, long tableId,
        long columnId, UpdateDraftColumnReqDto req)
        => throw new NotImplementedException();

    public Task<SchemaChangeResDto> AddDraftColumnReferenceAsync(long projectId, long databaseId, Guid userId,
        long tableId, long columnId, AddColumnReferenceReqDto req)
        => throw new NotImplementedException();

    public Task<SchemaChangeResDto> RemoveDraftColumnReferenceAsync(long projectId, long databaseId, Guid userId,
        long tableId, long columnId)
        => throw new NotImplementedException();

    public Task RestoreDraftToChangeAsync(long projectId, long databaseId, Guid userId, long targetChangeId)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<DraftChangeItemResDto>> GetDraftChangesAsync(long projectId, long databaseId, Guid userId,
        int limit, int offset, string order, DateTime? from, DateTime? to)
        => throw new NotImplementedException();

    public Task<SchemaPublishedVersionResDto> PublishAsync(long projectId, long databaseId, Guid userId,
        PublishSchemaReqDto req)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<SchemaPublishedVersionResDto>> GetVersionsAsync(long projectId, long databaseId,
        Guid userId)
        => throw new NotImplementedException();

    public Task RestorePublishedVersionAsync(long projectId, long databaseId, Guid userId, int versionNumber,
        string? comment)
        => throw new NotImplementedException();
}

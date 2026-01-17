public interface IScriptService
{
    Task<CreateSavedScriptResDto> CreateAsync(long projectId, CreateSavedScriptReqDto dto, Guid userId);
    Task<CreateSavedScriptResDto> GetByIdAsync(long projectId, long scriptId, Guid userId);
    Task<UpdateSavedScriptResDto> UpdateMetadataAsync(long projectId, long scriptId, UpdateSavedScriptReqDto dto, Guid userId);
    Task<RunSavedScriptResDto> RunAsync(long projectId, long scriptId, RunSavedScriptReqDto dto, Guid userId);
    Task<SearchSavedScriptsResDto> SearchAutocompleteAsync(long projectId, SearchSavedScriptsReqDto dto, Guid userId);
    Task<ShareSavedScriptResDto> ShareAsync(long projectId, long scriptId, ShareSavedScriptReqDto dto, Guid userId);
    Task<List<ScriptOverviewItemResDto>> GetOverviewAsync(Guid userId, GetScriptsOverviewReqDto dto);
}

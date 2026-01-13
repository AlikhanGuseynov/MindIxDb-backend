namespace MindIxDb.Infrastructure.Repositories;

public interface IScriptRepository
{
    Task<SavedScript?> GetByIdAsync(long id);
    Task<SavedScript?> GetByIdWithSharesAsync(long id);
    Task AddAsync(SavedScript script);
    Task SaveChangesAsync();
    Task<List<SavedScript>> SearchAsync(Guid ownerUserId, long projectId, string? query, int limit);
    Task<List<ScriptAccessRow>> GetAccessibleScriptsForUserAsync(Guid userId, IReadOnlyCollection<long> projectIds, string? query);
}

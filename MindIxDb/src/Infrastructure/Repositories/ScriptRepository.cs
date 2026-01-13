using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

namespace MindIxDb.Infrastructure.Repositories;

public class ScriptRepository : IScriptRepository
{
    private readonly AppDbContext _context;

    public ScriptRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<SavedScript?> GetByIdAsync(long id)
    {
        return await _context.SavedScripts.FirstOrDefaultAsync(s => s.Id == id);
    }

    public async Task<SavedScript?> GetByIdWithSharesAsync(long id)
    {
        return await _context.SavedScripts
            .Include(s => s.SharedUsers)
            .FirstOrDefaultAsync(s => s.Id == id);
    }

    public async Task AddAsync(SavedScript script)
    {
        await _context.SavedScripts.AddAsync(script);
    }

    public async Task SaveChangesAsync()
    {
        await _context.SaveChangesAsync();
    }

    public async Task<List<SavedScript>> SearchAsync(Guid ownerUserId, long projectId, string? query, int limit)
    {
        var baseQuery = _context.SavedScripts
            .AsNoTracking()
            .Where(s => s.OwnerUserId == ownerUserId && s.ProjectId == projectId);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var normalized = query.Trim().ToLower();
            baseQuery = baseQuery.Where(s =>
                s.Name.ToLower().Contains(normalized)
                || (s.Description != null && s.Description.ToLower().Contains(normalized)));
        }

        return await baseQuery
            .OrderBy(s => s.Name)
            .Take(limit)
            .ToListAsync();
    }

    public async Task<List<ScriptAccessRow>> GetAccessibleScriptsForUserAsync(
        Guid userId,
        IReadOnlyCollection<long> projectIds,
        string? query)
    {
        if (projectIds.Count == 0)
            return new List<ScriptAccessRow>();

        var baseQuery = _context.SavedScripts
            .AsNoTracking()
            .Where(s => projectIds.Contains(s.ProjectId));

        if (!string.IsNullOrWhiteSpace(query))
        {
            var normalized = query.Trim().ToLower();
            baseQuery = baseQuery.Where(s =>
                s.Name.ToLower().Contains(normalized)
                || (s.Description != null && s.Description.ToLower().Contains(normalized)));
        }

        var queryWithAccess =
            from script in baseQuery
            let isShared = _context.SavedScriptShares
                .Any(share => share.SavedScriptId == script.Id && share.UserId == userId)
            where script.OwnerUserId == userId
                  || script.Visibility == SavedScriptVisibility.Project
                  || (script.Visibility == SavedScriptVisibility.SharedUsers && isShared)
            select new ScriptAccessRow
            {
                Script = script,
                IsSharedWithUser = isShared
            };

        return await queryWithAccess.ToListAsync();
    }
}

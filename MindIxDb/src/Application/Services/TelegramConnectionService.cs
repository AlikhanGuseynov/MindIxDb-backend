using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class TelegramConnectionService : ITelegramConnectionService
{
    private readonly AppDbContext _db;
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hash;

    public TelegramConnectionService(AppDbContext db, IAccessGuard accessGuard, IHashIdEncoder hash)
    {
        _db = db;
        _accessGuard = accessGuard;
        _hash = hash;
    }

    public async Task<IReadOnlyList<TelegramConnectionResDto>> GetProjectConnectionsAsync(long projectId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var connections = await _db.TelegramConnections
            .AsNoTracking()
            .Where(c => c.ProjectId == projectId)
            .OrderByDescending(c => c.CreatedAtUtc)
            .ToListAsync();

        return connections.Select(c => new TelegramConnectionResDto
        {
            Id = _hash.Encode(c.Id),
            ChatId = c.ChatId,
            IsConnected = c.IsConnected,
            CreatedAtUtc = c.CreatedAtUtc,
            UpdatedAtUtc = c.UpdatedAtUtc
        }).ToList();
    }
}

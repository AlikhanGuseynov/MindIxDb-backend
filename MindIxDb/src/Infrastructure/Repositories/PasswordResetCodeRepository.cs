using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class PasswordResetCodeRepository : IPasswordResetCodeRepository
{
    private readonly AppDbContext _db;

    public PasswordResetCodeRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task CreateAsync(PasswordResetCode code)
    {
        await _db.PasswordResetCodes.AddAsync(code);
        await _db.SaveChangesAsync();
    }

    public async Task<PasswordResetCode?> GetByUserAndCodeHashAsync(Guid userId, string codeHash)
    {
        return await _db.PasswordResetCodes
            .Where(c => c.UserId == userId && c.CodeHash == codeHash)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync();
    }

    public async Task<PasswordResetCode?> GetLatestActiveByUserAsync(Guid userId, DateTime now)
    {
        return await _db.PasswordResetCodes
            .Where(c => c.UserId == userId && c.UsedAt == null && c.ExpiresAt > now)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync();
    }

    public async Task UpdateAsync(PasswordResetCode code)
    {
        _db.PasswordResetCodes.Update(code);
        await _db.SaveChangesAsync();
    }

    public async Task InvalidateActiveByUserAsync(Guid userId, DateTime now)
    {
        var activeCodes = await _db.PasswordResetCodes
            .Where(c => c.UserId == userId && c.UsedAt == null && c.ExpiresAt > now)
            .ToListAsync();

        if (!activeCodes.Any()) return;

        foreach (var code in activeCodes)
        {
            code.UsedAt = now;
        }

        await _db.SaveChangesAsync();
    }
}

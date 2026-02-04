using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class EmailConfirmationCodeRepository : IEmailConfirmationCodeRepository
{
    private readonly AppDbContext _db;

    public EmailConfirmationCodeRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task CreateAsync(EmailConfirmationCode code)
    {
        await _db.EmailConfirmationCodes.AddAsync(code);
        await _db.SaveChangesAsync();
    }

    public async Task<EmailConfirmationCode?> GetByUserAndCodeHashAsync(Guid userId, string codeHash)
    {
        return await _db.EmailConfirmationCodes
            .Where(c => c.UserId == userId && c.CodeHash == codeHash)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync();
    }

    public async Task<EmailConfirmationCode?> GetLatestActiveByUserAsync(Guid userId, DateTime now)
    {
        return await _db.EmailConfirmationCodes
            .Where(c => c.UserId == userId && c.UsedAt == null && c.ExpiresAt > now)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync();
    }

    public async Task UpdateAsync(EmailConfirmationCode code)
    {
        _db.EmailConfirmationCodes.Update(code);
        await _db.SaveChangesAsync();
    }

    public async Task InvalidateActiveByUserAsync(Guid userId, DateTime now)
    {
        var activeCodes = await _db.EmailConfirmationCodes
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

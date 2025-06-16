// MindixDb.Application/Services/AccessGuard.cs

using mindixdb.Infrastructure.DbContexts;

public class AccessGuard : IAccessGuard
{
    private readonly AppDbContext _context;

    public AccessGuard(AppDbContext context)
    {
        _context = context;
    }

    public async Task ThrowIfNotOrganizationAdmin(Guid userId, long organizationId)
    {
        // var isAdmin = await _context.OrganizationMembers
        //     .AnyAsync(m => m.UserId == userId &&
        //                    m.OrganizationId == organizationId &&
        //                    (m.Role == UserRole.Admin || m.Role == UserRole.Owner));
        //
        // if (!isAdmin)
            // throw new UnauthorizedException("Недостаточно прав");
    }
}
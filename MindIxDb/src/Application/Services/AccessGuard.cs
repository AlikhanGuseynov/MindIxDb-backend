// MindIxDb.Application/Services/AccessGuard.cs

using Microsoft.EntityFrameworkCore;
using MindIxDb.Domain.Enums;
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
        //     throw new UnauthorizedException("Недостаточно прав");
    }

    public async Task EnsureProjectAccess(long projectId, Guid userId)
    {
        var exists = await _context.ProjectMembers
            .AnyAsync(pm => pm.ProjectId == projectId && pm.UserId == userId);

        if (!exists)
            throw new CustomException(ErrorCode.DoseNotHaveAccessToProject);
    }

    public async Task EnsureProjectOwner(long projectId, Guid userId)
    {
        var member = await _context.ProjectMembers
            .FirstOrDefaultAsync(pm => pm.ProjectId == projectId && pm.UserId == userId);

        if (member?.Role != UserRole.Admin)
            throw new CustomException(ErrorCode.OnlyAdminCanDoIt);
    }

    public async Task EnsureOrganizationAccess(long orgId, Guid userId)
    {
        var exists = await _context.OrganizationMembers
            .AnyAsync(m => m.OrganizationId == orgId && m.UserId == userId);

        if (!exists)
            throw new CustomException(ErrorCode.DoseNotHaveAccessToOrganizations);
    }
}
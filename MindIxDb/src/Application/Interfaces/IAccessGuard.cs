public interface IAccessGuard
{
    Task ThrowIfNotOrganizationAdmin(Guid userId, long organizationId);
    Task EnsureProjectAccess(long projectId, Guid userId);
    Task EnsureProjectOwner(long projectId, Guid userId);
    Task EnsureOrganizationAccess(long orgId, Guid userId);
}
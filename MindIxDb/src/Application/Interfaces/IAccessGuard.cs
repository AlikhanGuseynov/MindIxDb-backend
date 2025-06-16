public interface IAccessGuard
{
    Task ThrowIfNotOrganizationAdmin(Guid userId, long organizationId);
}
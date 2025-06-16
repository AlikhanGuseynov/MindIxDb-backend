public interface IAccessGuard
{
    Task ThrowIfNotOrganizationAdmin(long userId, long organizationId);
}
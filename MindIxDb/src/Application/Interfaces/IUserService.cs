public interface IUserService
{
    Guid GetCurrentUserId();
    Task<User> GetByIdAsync(long id);
    Task<User?> GetByEmailAsync(string email);
}
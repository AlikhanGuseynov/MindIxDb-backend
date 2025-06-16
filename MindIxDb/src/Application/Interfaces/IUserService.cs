public interface IUserService
{
    long GetCurrentUserId();
    Task<User> GetByIdAsync(long id);
    Task<User?> GetByEmailAsync(string email);
}
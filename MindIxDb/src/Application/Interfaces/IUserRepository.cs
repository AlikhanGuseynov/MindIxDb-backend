public interface IUserRepository
{
    Task<bool> ExistsByEmailAsync(string email);
    Task<User?> GetByEmailAsync(string email);
    Task<User?> GetByIdAsync(Guid id);
    Task CreateAsync(User user);
    Task UpdateAsync(User user);

    // Task<IEnumerable<Organization>> GetUserOrganizationsAsync(Guid userId);
    // Task<IEnumerable<Project>> GetUserProjectsAsync(Guid userId);
}

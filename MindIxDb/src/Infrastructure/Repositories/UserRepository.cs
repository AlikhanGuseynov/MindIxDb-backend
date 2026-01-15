using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class UserRepository : IUserRepository
{
    private readonly AppDbContext _db;

    public UserRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<bool> ExistsByEmailAsync(string email)
    {
        return await _db.Users.AnyAsync(u => u.Email == email);
    }

    public async Task<User?> GetByEmailAsync(string email)
    {
        return await _db.Users.FirstOrDefaultAsync(u => u.Email == email);
    }

    public async Task<User?> GetByIdAsync(Guid id)
    {
        return await _db.Users.FindAsync(id);
    }

    public async Task CreateAsync(User user)
    {
        await _db.Users.AddAsync(user);
        await _db.SaveChangesAsync();
    }

    public async Task UpdateAsync(User user)
    {
        _db.Users.Update(user);
        await _db.SaveChangesAsync();
    }

    // public async Task<IEnumerable<Organization>> GetUserOrganizationsAsync(Guid userId)
    // {
    //     return await _db.OrganizationMembers
    //         .Where(m => m.UserId == userId)
    //         .Include(m => m.Organization)
    //         .Select(m => m.Organization)
    //         .ToListAsync();
    // }
    //
    // public async Task<IEnumerable<Project>> GetUserProjectsAsync(Guid userId)
    // {
    //     return await _db.ProjectMembers
    //         .Where(m => m.UserId == userId)
    //         .Include(m => m.Project)
    //         .Select(m => m.Project)
    //         .ToListAsync();
    // }
}

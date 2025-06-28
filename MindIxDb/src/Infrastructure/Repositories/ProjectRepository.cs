using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

namespace MindIxDb.Infrastructure.Repositories;

public class ProjectRepository : IProjectRepository
{
    private readonly AppDbContext _context;

    public ProjectRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(Project project)
    {
        await _context.Projects.AddAsync(project);
    }

    public void Remove(Project project)
    {
        _context.Projects.Remove(project);
    }

    public async Task SaveChangesAsync()
    {
        await _context.SaveChangesAsync();
    }

    public async Task<Project?> GetByIdAsync(long id)
    {
        return await _context.Projects.FirstOrDefaultAsync(p => p.Id == id);
    }

    public async Task<List<Project>> GetByOrganizationIdAsync(long orgId)
    {
        return await _context.Projects
            .Where(p => p.OrganizationId == orgId)
            .Include(p => p.ProjectMembers)
            .ThenInclude(p => p.User)
            .ToListAsync();
    }

    public async Task<bool> ExistsByNameInOrganization(string name, long organizationId)
    {
        return await _context.Projects
            .AnyAsync(p => p.OrganizationId == organizationId && p.Name == name);
    }
    
    public IQueryable<Project> Query()
    {
        return _context.Projects.AsQueryable();
    }
}
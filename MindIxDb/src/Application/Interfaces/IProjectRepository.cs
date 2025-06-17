using MindIxDb.Application.DTOs;

namespace MindIxDb.Infrastructure.Repositories;

public interface IProjectRepository
{
    Task<Project?> GetByIdAsync(long id); // ← сущность
    Task<List<Project>> GetByOrganizationIdAsync(long orgId);
    Task AddAsync(Project project);
    void Remove(Project project);
    Task SaveChangesAsync();
    Task<bool> ExistsByNameInOrganization(string name, long organizationId);

}
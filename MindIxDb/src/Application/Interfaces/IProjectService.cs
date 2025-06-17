using MindIxDb.Application.DTOs;

namespace MindIxDb.Application.Interfaces;

public interface IProjectService
{
    Task<ProjectResDto> CreateAsync(CreateProjectReqDto dto, Guid userId);
    Task<ProjectResDto> GetByIdAsync(long id);
    Task<List<ProjectResDto>> GetAllByOrganizationAsync(long organizationId);
    Task UpdateAsync(long id, CreateProjectReqDto dto);
    Task DeleteAsync(long id);
}
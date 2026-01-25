using AutoMapper;
using Microsoft.EntityFrameworkCore;
using MindIxDb.Application.DTOs;
using MindIxDb.Application.Interfaces;
using MindIxDb.Domain.Entities;
using MindIxDb.Domain.Enums;
using MindIxDb.Infrastructure.Repositories;

namespace MindIxDb.Application.Services;

public class ProjectService : IProjectService
{
    private readonly IHashIdEncoder _hashId;
    private readonly IMapper _mapper;
    private readonly IGenericRepository<ProjectMember> _memberRepository;
    private readonly IProjectRepository _projectRepository;

    public ProjectService(
        IProjectRepository projectRepository,
        IGenericRepository<ProjectMember> memberRepository,
        IMapper mapper,
        IHashIdEncoder hashId)
    {
        _projectRepository = projectRepository;
        _memberRepository = memberRepository;
        _mapper = mapper;
        _hashId = hashId;
    }

    public async Task<ProjectResDto> CreateAsync(CreateProjectReqDto dto, Guid userId)
    {
        var organizationId = _hashId.Decode(dto.OrganizationHash);
        var exists = await _projectRepository.ExistsByNameInOrganization(dto.Name, organizationId);
        if (exists)
            throw new CustomException(ErrorCode.ProjectAlreadyExists);

        var project = new Project
        {
            Name = dto.Name,
            Description = dto.Description,
            OrganizationId = organizationId
        };

        await _projectRepository.AddAsync(project);
        await _projectRepository.SaveChangesAsync();

        var member = new ProjectMember
        {
            ProjectId = project.Id,
            UserId = userId,
            Role = UserRole.Admin
        };

        await _memberRepository.AddAsync(member);
        await _memberRepository.SaveChangesAsync();

        var projectWithMembers = await _projectRepository.Query()
            .Include(p => p.ProjectMembers)
            .ThenInclude(pm => pm.User)
            .FirstOrDefaultAsync(p => p.Id == project.Id);

        return _mapper.Map<ProjectResDto>(projectWithMembers);
    }

    public async Task<ProjectResDto> GetByIdAsync(long id)
    {
        var project = await _projectRepository.Query()
                          .Include(p => p.ProjectMembers)
                          .ThenInclude(pm => pm.User)
                          .FirstOrDefaultAsync(p => p.Id == id)
                      ?? throw new CustomException(ErrorCode.ProjectNotFound);

        return _mapper.Map<ProjectResDto>(project);
    }


    public async Task<List<ProjectResDto>> GetAllByOrganizationAsync(long orgId)
    {
        var projects = await _projectRepository.GetByOrganizationIdAsync(orgId);
        return _mapper.Map<List<ProjectResDto>>(projects);
    }

    public async Task UpdateAsync(long id, CreateProjectReqDto dto)
    {
        var project = await _projectRepository.GetByIdAsync(id)
                      ?? throw new CustomException(ErrorCode.ProjectNotFound);

        project.Name = dto.Name;
        project.Description = dto.Description;

        await _projectRepository.SaveChangesAsync();
    }

    public async Task DeleteAsync(long id)
    {
        var project = await _projectRepository.GetByIdAsync(id)
                      ?? throw new CustomException(ErrorCode.ProjectNotFound);

        project.IsDeleted = true;
        project.DeletedAt = DateTime.UtcNow;
        await _projectRepository.SaveChangesAsync();
    }
}

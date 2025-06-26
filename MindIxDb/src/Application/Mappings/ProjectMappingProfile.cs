using AutoMapper;
using MindIxDb.Application.DTOs;
using MindIxDb.Application.Mappings;

namespace MindIxDb.Application.Mappings;

public class ProjectMappingProfile : Profile
{
    public ProjectMappingProfile()
    {
        CreateMap<Project, ProjectResDto>()
            .ForMember(dest => dest.Id,
                opt => opt.MapFrom<ProjectIdHashResolver>())
            .ForMember(dest => dest.OrganizationId,
                opt => opt.MapFrom<OrganizationIdHashResolver>());
    }
}
using AutoMapper;
using MindIxDb.Application.DTOs;
using MindIxDb.Domain.Entities;

namespace MindIxDb.Application.Mappings;

public class ProjectMappingProfile : Profile
{
    public ProjectMappingProfile()
    {
        CreateMap<Project, ProjectResDto>()
            .ForMember(dest => dest.Id,
                opt => opt.MapFrom<ProjectIdHashResolver>())
            .ForMember(dest => dest.OrganizationId,
                opt => opt.MapFrom<OrganizationIdHashResolver>())
            .ForMember(dest => dest.Members,
                opt => opt.MapFrom(src => src.ProjectMembers));

        CreateMap<ProjectMember, ProjectMemberResDto>()
            .ForMember(dest => dest.UserId,
                opt => opt.MapFrom(src => src.User.Id))
            .ForMember(dest => dest.Name,
                opt => opt.MapFrom(src => src.User.Name))
            .ForMember(dest => dest.Surname,
                opt => opt.MapFrom(src => src.User.Surname))
            .ForMember(dest => dest.AvatarUrl,
                opt => opt.MapFrom(src => src.User.AvatarUrl))
            .ForMember(dest => dest.Role,
                opt => opt.MapFrom(src => src.Role.ToString()));
    }
}
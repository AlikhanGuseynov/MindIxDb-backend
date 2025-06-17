using AutoMapper;
using MindixDb.Application.DTOs;

namespace MindIxDb.Application.Mappings;

public class ProjectMappingProfile : Profile
{
    public ProjectMappingProfile()
    {
        CreateMap<Project, ProjectResDto>();
    }
}
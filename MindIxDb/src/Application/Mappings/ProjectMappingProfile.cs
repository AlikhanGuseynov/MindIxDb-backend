using AutoMapper;
using MindIxDb.Application.DTOs;

namespace MindIxDb.Application.Mappings;

public class ProjectMappingProfile : Profile
{
    public ProjectMappingProfile()
    {
        CreateMap<Project, ProjectResDto>();
    }
}
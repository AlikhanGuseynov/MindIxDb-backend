using AutoMapper;
using MindIxDb.Application.DTOs;

namespace MindixDb.Application.Mappings;

public class OrganizationIdHashResolver : IValueResolver<Project, ProjectResDto, string>
{
    private readonly IHashIdEncoder _encoder;

    public OrganizationIdHashResolver(IHashIdEncoder encoder)
    {
        _encoder = encoder;
    }

    public string Resolve(Project source, ProjectResDto destination, string destMember, ResolutionContext context)
    {
        return _encoder.Encode(source.OrganizationId);
    }
}
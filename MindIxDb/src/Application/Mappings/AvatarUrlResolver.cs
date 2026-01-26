using AutoMapper;
using Microsoft.Extensions.Configuration;
using MindIxDb.Application.DTOs;
using MindIxDb.Domain.Entities;

namespace MindIxDb.Application.Mappings;

public class AvatarUrlResolver : IValueResolver<ProjectMember, ProjectMemberResDto, string?>
{
    private readonly string? _baseUrl;

    public AvatarUrlResolver(IConfiguration configuration)
    {
        _baseUrl = configuration["System:BaseUrl"]?.TrimEnd('/');
    }

    public string? Resolve(ProjectMember source, ProjectMemberResDto destination, string? destMember,
        ResolutionContext context)
    {
        var avatarUrl = source.User.AvatarUrl;
        if (string.IsNullOrWhiteSpace(avatarUrl))
            return null;

        if (Uri.TryCreate(avatarUrl, UriKind.Absolute, out var absolute))
            return absolute.ToString();

        if (string.IsNullOrWhiteSpace(_baseUrl))
            return avatarUrl;

        var relative = avatarUrl.StartsWith("/") ? avatarUrl : "/" + avatarUrl;
        return _baseUrl + relative;
    }
}

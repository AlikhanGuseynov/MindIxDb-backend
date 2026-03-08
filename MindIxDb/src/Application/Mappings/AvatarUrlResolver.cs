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
        {
            if (absolute.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                absolute.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return absolute.ToString();
            }

            if (absolute.Scheme.Equals(Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase))
            {
                var relativeFromFile = absolute.LocalPath.Replace('\\', '/');
                var normalizedRelative = relativeFromFile.StartsWith("/")
                    ? relativeFromFile
                    : "/" + relativeFromFile;

                if (string.IsNullOrWhiteSpace(_baseUrl))
                    return normalizedRelative;

                return _baseUrl + normalizedRelative;
            }
        }

        if (string.IsNullOrWhiteSpace(_baseUrl))
            return avatarUrl;

        var relative = avatarUrl.StartsWith("/") ? avatarUrl : "/" + avatarUrl;
        return _baseUrl + relative;
    }
}

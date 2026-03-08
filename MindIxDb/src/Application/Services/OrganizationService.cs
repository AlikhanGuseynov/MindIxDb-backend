// Application/Services/OrganizationService.cs

using Microsoft.EntityFrameworkCore;
using MindIxDb.Domain.Enums;

public class OrganizationService : IOrganizationService
{
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hashId;
    private readonly IGenericRepository<OrganizationMember> _orgMemberRepo;
    private readonly IGenericRepository<Organization> _repo;
    private readonly IUserRepository _users;
    private readonly string? _baseUrl;


    public OrganizationService(
        IGenericRepository<Organization> repo,
        IGenericRepository<OrganizationMember> orgMemberRepo,
        IAccessGuard accessGuard,
        IHashIdEncoder hashId,
        IUserRepository users,
        IConfiguration configuration
    )
    {
        _repo = repo;
        _orgMemberRepo = orgMemberRepo;
        _accessGuard = accessGuard;
        _hashId = hashId;
        _users = users;
        _baseUrl = configuration["System:BaseUrl"]?.TrimEnd('/');
    }

    public async Task<OrganizationResDto> CreateAsync(OrganizationReqDto dto, Guid userId)
    {
        var exists = await _repo.ExistsAsync(o => o.Name == dto.Name);
        if (exists)
            throw new CustomException(ErrorCode.OrganizationAlreadyExists);

        var org = new Organization
        {
            Name = dto.Name,
            Description = dto.Description,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userId
        };

        await _repo.AddAsync(org);
        await _repo.SaveChangesAsync();

        // Добавляем создателя как участника
        var orgMember = new OrganizationMember
        {
            OrganizationId = org.Id,
            UserId = userId,
            JoinedAt = DateTime.UtcNow,
            InvitedBy = userId,
            Role = UserRole.Admin
        };

        await _orgMemberRepo.AddAsync(orgMember);
        await _orgMemberRepo.SaveChangesAsync();

        var user = await _users.GetByIdAsync(userId);

        return new OrganizationResDto
        {
            Id = _hashId.Encode(org.Id),
            Name = org.Name,
            Description = org.Description,
            Members = new List<OrganizationMemberResDto>
            {
                new()
                {
                    UserId = user.Id,
                    Name = user.Name,
                    Surname = user.Surname,
                    AvatarUrl = ToAbsoluteUrl(user.AvatarUrl),
                    Role = UserRole.Admin.ToString()
                }
            }
        };
    }

    public async Task<OrganizationResDto> GetByIdAsync(string hashId)
    {
        var id = _hashId.Decode(hashId);
        var org = await _repo.Query()
                      .Include(o => o.Members)
                      .ThenInclude(m => m.User)
                      .FirstOrDefaultAsync(o => o.Id == id)
                  ?? throw new CustomException(ErrorCode.OrganizationNotFound);

        return new OrganizationResDto
        {
            Id = hashId,
            Name = org.Name,
            Description = org.Description,
            CreatedAt = org.CreatedAt,
            Members = org.Members.Select(m => new OrganizationMemberResDto
            {
                UserId = m.User.Id,
                Name = m.User.Name,
                Surname = m.User.Surname,
                AvatarUrl = ToAbsoluteUrl(m.User.AvatarUrl),
                Role = m.Role.ToString()
            }).ToList()
        };
    }

    public async Task<List<OrganizationResDto>> GetAllForUserAsync(Guid userId)
    {
        var organizations = await _repo.Query()
            .Where(o =>
                o.CreatedById == userId ||
                o.Members.Any(m => m.UserId == userId)
            )
            .Select(o => new OrganizationResDto
            {
                Id = _hashId.Encode(o.Id),
                Name = o.Name,
                Description = o.Description,
                Members = o.Members.Select(m => new OrganizationMemberResDto
                {
                UserId = m.User.Id,
                Name = m.User.Name,
                Surname = m.User.Surname,
                AvatarUrl = m.User.AvatarUrl,
                Role = m.Role.ToString()
            }).ToList()
            })
            .ToListAsync();

        foreach (var organization in organizations)
        {
            foreach (var member in organization.Members)
            {
                member.AvatarUrl = ToAbsoluteUrl(member.AvatarUrl);
            }
        }

        return organizations;
    }

    public async Task<OrganizationResDto> UpdateAsync(string hashId, OrganizationReqDto dto, Guid userId)
    {
        var id = _hashId.Decode(hashId);
        var org = await _repo.GetByIdAsync(id) ?? throw new CustomException(ErrorCode.OrganizationNotFound);

        await _accessGuard.ThrowIfNotOrganizationAdmin(userId, id);

        org.Name = dto.Name;
        await _repo.SaveChangesAsync();

        return new OrganizationResDto
        {
            Id = hashId,
            Name = org.Name
        };
    }

    public async Task DeleteAsync(string hashId, Guid userId)
    {
        var id = _hashId.Decode(hashId);
        await _accessGuard.ThrowIfNotOrganizationAdmin(userId, id);

        var org = await _repo.GetByIdAsync(id) ?? throw new CustomException(ErrorCode.OrganizationNotFound);

        _repo.Remove(org);
        await _repo.SaveChangesAsync();
    }

    private string? ToAbsoluteUrl(string? avatarUrl)
    {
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

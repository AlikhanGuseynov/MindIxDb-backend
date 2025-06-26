// Application/Services/OrganizationService.cs

using Microsoft.EntityFrameworkCore;

public class OrganizationService : IOrganizationService
{
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hashId;
    private readonly IGenericRepository<Organization> _repo;
    private readonly IGenericRepository<OrganizationMember> _orgMemberRepo;

    public OrganizationService(
        IGenericRepository<Organization> repo,
        IGenericRepository<OrganizationMember> orgMemberRepo,
        IAccessGuard accessGuard,
        IHashIdEncoder hashId
        )
    {
        _repo = repo;
        _orgMemberRepo = orgMemberRepo;
        _accessGuard = accessGuard;
        _hashId = hashId;
    }

    public async Task<OrganizationResDto> CreateAsync(OrganizationReqDto dto, Guid userId)
    {
        var exists = await _repo.ExistsAsync(o => o.Name == dto.Name);
        if (exists)
            throw new CustomException(ErrorCode.OrganizationAlreadyExists);

        var org = new Organization
        {
            Name = dto.Name,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userId
        };

        await _repo.AddAsync(org);
        await _repo.SaveChangesAsync();

        // Добавляем создателя как участника организации
        var orgMember = new OrganizationMember
        {
            OrganizationId = org.Id,
            UserId = userId,
            JoinedAt = DateTime.UtcNow,
            InvitedBy = userId,
        };

        await _orgMemberRepo.AddAsync(orgMember);
        await _orgMemberRepo.SaveChangesAsync();

        return new OrganizationResDto
        {
            Id = _hashId.Encode(org.Id),
            Name = org.Name
        };
    }


    public async Task<OrganizationResDto> GetByIdAsync(string hashId)
    {
        var id = _hashId.Decode(hashId);
        var org = await _repo.GetByIdAsync(id) ?? throw new CustomException(ErrorCode.OrganizationNotFound);

        return new OrganizationResDto
        {
            Id = hashId,
            Name = org.Name
        };
    }

    public async Task<List<OrganizationResDto>> GetAllForUserAsync(Guid userId)
    {
        var result = await _repo.Query()
            .Where(o => o.CreatedById == userId)
            .Select(o => new OrganizationResDto
            {
                Id = _hashId.Encode(o.Id),
                Name = o.Name
            })
            .ToListAsync();

        return result;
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
}
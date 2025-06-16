// Application/Services/OrganizationService.cs

using Microsoft.EntityFrameworkCore;

public class OrganizationService : IOrganizationService
{
    private readonly IGenericRepository<Organization> _repo;
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hashId;

    public OrganizationService(
        IGenericRepository<Organization> repo,
        IAccessGuard accessGuard,
        IHashIdEncoder hashId)
    {
        _repo = repo;
        _accessGuard = accessGuard;
        _hashId = hashId;
    }

    public async Task<OrganizationResDto> CreateAsync(OrganizationReqDto dto, long userId)
    {
        var org = new Organization
        {
            Name = dto.Name,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userId
        };

        await _repo.AddAsync(org);
        await _repo.SaveChangesAsync();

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

    public async Task<List<OrganizationResDto>> GetAllForUserAsync(long userId)
    {
        var result = await _repo.Query()
            .Select(o => new OrganizationResDto
            {
                Id = _hashId.Encode(o.Id),
                Name = o.Name
            })
            .ToListAsync();

        return result;
    }

    public async Task<OrganizationResDto> UpdateAsync(string hashId, OrganizationReqDto dto, long userId)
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

    public async Task DeleteAsync(string hashId, long userId)
    {
        var id = _hashId.Decode(hashId);
        await _accessGuard.ThrowIfNotOrganizationAdmin(userId, id);

        var org = await _repo.GetByIdAsync(id) ?? throw new CustomException(ErrorCode.OrganizationNotFound);

        _repo.Remove(org);
        await _repo.SaveChangesAsync();
    }
}

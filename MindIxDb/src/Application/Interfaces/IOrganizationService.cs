// Application/Interfaces/IOrganizationService.cs

public interface IOrganizationService
{
    Task<OrganizationResDto> CreateAsync(OrganizationReqDto dto, Guid userId);
    Task<OrganizationResDto> GetByIdAsync(string hashId);
    Task<List<OrganizationResDto>> GetAllForUserAsync(Guid userId);
    Task<OrganizationResDto> UpdateAsync(string hashId, OrganizationReqDto dto, Guid userId);
    Task DeleteAsync(string hashId, Guid userId);
}
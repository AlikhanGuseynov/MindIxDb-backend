// Application/Interfaces/IOrganizationService.cs
public interface IOrganizationService
{
    Task<OrganizationResDto> CreateAsync(OrganizationReqDto dto, long userId);
    Task<OrganizationResDto> GetByIdAsync(string hashId);
    Task<List<OrganizationResDto>> GetAllForUserAsync(long userId);
    Task<OrganizationResDto> UpdateAsync(string hashId, OrganizationReqDto dto, long userId);
    Task DeleteAsync(string hashId, long userId);
}
using Microsoft.AspNetCore.Http;

public interface IProfileService
{
    Task<GetMyProfileResDto> GetMyProfileAsync(Guid userId);
    Task<UpdateMyProfileResDto> UpdateMyProfileAsync(Guid userId, UpdateMyProfileReqDto dto);
    Task<UploadMyAvatarResDto> UploadAvatarAsync(Guid userId, IFormFile file);
    Task DeleteAvatarAsync(Guid userId);
}

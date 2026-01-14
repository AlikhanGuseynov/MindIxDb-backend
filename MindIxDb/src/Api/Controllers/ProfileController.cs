using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/profile")]
public class ProfileController : ControllerBase
{
    private readonly IProfileService _profileService;
    private readonly IUserService _userService;

    public ProfileController(IProfileService profileService, IUserService userService)
    {
        _profileService = profileService;
        _userService = userService;
    }

    [HttpGet("me")]
    public async Task<IActionResult> GetMyProfile()
    {
        var userId = _userService.GetCurrentUserId();
        var profile = await _profileService.GetMyProfileAsync(userId);
        return Ok(profile);
    }

    [HttpPatch("me")]
    public async Task<IActionResult> UpdateMyProfile([FromBody] UpdateMyProfileReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var profile = await _profileService.UpdateMyProfileAsync(userId, dto);
        return Ok(profile);
    }

    [HttpPost("me/avatar")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadAvatar([FromForm] UploadMyAvatarReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _profileService.UploadAvatarAsync(userId, dto.File);
        return Ok(result);
    }

    [HttpDelete("me/avatar")]
    public async Task<IActionResult> DeleteAvatar()
    {
        var userId = _userService.GetCurrentUserId();
        await _profileService.DeleteAvatarAsync(userId);
        return NoContent();
    }
}

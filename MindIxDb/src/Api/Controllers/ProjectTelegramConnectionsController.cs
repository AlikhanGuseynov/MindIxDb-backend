using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/projects/{projectId}/telegram-connections")]
public class ProjectTelegramConnectionsController : ControllerBase
{
    private readonly ITelegramConnectionService _service;
    private readonly IHashIdEncoder _hash;
    private readonly IUserService _userService;

    public ProjectTelegramConnectionsController(
        ITelegramConnectionService service,
        IHashIdEncoder hash,
        IUserService userService)
    {
        _service = service;
        _hash = hash;
        _userService = userService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TelegramConnectionResDto>>> GetConnections(string projectId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.GetProjectConnectionsAsync(pid, userId);
        return Ok(result);
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/projects/{projectId}/integrations")]
public class IntegrationsController : ControllerBase
{
    private readonly IIntegrationsService _service;
    private readonly IHashIdEncoder _hash;
    private readonly IUserService _userService;

    public IntegrationsController(IIntegrationsService service, IHashIdEncoder hash, IUserService userService)
    {
        _service = service;
        _hash = hash;
        _userService = userService;
    }

    [HttpPost("telegram/connect")]
    public async Task<ActionResult<StartIntegrationConnectResDto>> StartTelegramConnect(string projectId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.StartTelegramConnectAsync(pid, userId);
        return Ok(result);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<IntegrationConnectionResDto>>> GetConnections(string projectId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.GetConnectionsAsync(pid, userId);
        return Ok(result);
    }

    [HttpPost("{connectionId}/test")]
    public async Task<ActionResult<IntegrationConnectionResDto>> TestConnection(string projectId, string connectionId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var cid = _hash.Decode(connectionId);
        var result = await _service.TestConnectionAsync(pid, userId, cid, HttpContext.RequestAborted);
        return Ok(result);
    }

    [HttpPatch("{connectionId}")]
    public async Task<ActionResult<IntegrationConnectionResDto>> UpdateConnection(
        string projectId,
        string connectionId,
        [FromBody] UpdateIntegrationConnectionReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var cid = _hash.Decode(connectionId);

        IntegrationConnectionResDto? result = null;

        if (!string.IsNullOrWhiteSpace(dto.DisplayName))
            result = await _service.RenameConnectionAsync(pid, userId, cid, dto.DisplayName);

        if (dto.IsEnabled.HasValue)
            result = await _service.ToggleConnectionAsync(pid, userId, cid, dto.IsEnabled.Value);

        if (result == null)
            throw new CustomException(ErrorCode.CustomText, "No changes provided.");

        return Ok(result);
    }

    [HttpDelete("{connectionId}")]
    public async Task<IActionResult> Disconnect(string projectId, string connectionId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var cid = _hash.Decode(connectionId);
        await _service.DisconnectAsync(pid, userId, cid);
        return NoContent();
    }
}

[Authorize]
[ApiController]
[Route("api/integrations")]
public class UserIntegrationsController : ControllerBase
{
    private readonly IIntegrationsService _service;
    private readonly IUserService _userService;

    public UserIntegrationsController(IIntegrationsService service, IUserService userService)
    {
        _service = service;
        _userService = userService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<IntegrationConnectionWithContextResDto>>> GetAllUserConnections()
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _service.GetAllUserConnectionsAsync(userId);
        return Ok(result);
    }
}

[ApiController]
[Route("api/integrations/telegram")]
public class TelegramIntegrationsController : ControllerBase
{
    private readonly ITelegramWebhookHandler _handler;
    private readonly IConfiguration _configuration;

    public TelegramIntegrationsController(ITelegramWebhookHandler handler, IConfiguration configuration)
    {
        _handler = handler;
        _configuration = configuration;
    }

    [AllowAnonymous]
    [HttpPost("webhook/{secret}")]
    public async Task<IActionResult> Webhook(string secret, [FromBody] TelegramWebhookUpdateDto update)
    {
        var expected = _configuration["Integrations:Telegram:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(expected) || !string.Equals(secret, expected, StringComparison.Ordinal))
            return NotFound();

        await _handler.HandleUpdateAsync(update, HttpContext.RequestAborted);
        return Ok();
    }
}

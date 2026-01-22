using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MindixDb.Application.DTOs.Common;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/projects/{projectId}/subscriptions")]
public class ProjectSubscriptionsController : ControllerBase
{
    private readonly IHashIdEncoder _hash;
    private readonly ISubscriptionService _service;
    private readonly IUserService _userService;

    public ProjectSubscriptionsController(
        ISubscriptionService service,
        IHashIdEncoder hash,
        IUserService userService)
    {
        _service = service;
        _hash = hash;
        _userService = userService;
    }

    [HttpGet]
    public async Task<ActionResult<List<SubscriptionResDto>>> GetList(string projectId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.GetListAsync(pid, userId);
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<SubscriptionResDto>> GetById(string projectId, string id)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        var result = await _service.GetByIdAsync(pid, sid, userId);
        return Ok(result);
    }

    [HttpPost]
    public async Task<ActionResult<SubscriptionResDto>> Create(string projectId, CreateSubscriptionReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.CreateAsync(pid, userId, dto);
        return Ok(result);
    }

    [HttpPost("from-message")]
    public async Task<ActionResult<SubscriptionSafeResDto>> CreateFromMessage(
        string projectId,
        CreateSubscriptionFromMessageReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.CreateFromMessageAsync(pid, userId, dto);
        return Ok(result);
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<SubscriptionResDto>> Update(string projectId, string id, UpdateSubscriptionReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        var result = await _service.UpdateAsync(pid, sid, userId, dto);
        return Ok(result);
    }

    [HttpPost("{id}/enable")]
    public async Task<IActionResult> Enable(string projectId, string id)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        await _service.EnableAsync(pid, sid, userId);
        return Ok();
    }

    [HttpPost("{id}/disable")]
    public async Task<IActionResult> Disable(string projectId, string id)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        await _service.DisableAsync(pid, sid, userId);
        return Ok();
    }

    [HttpPost("{id}/run-now")]
    public async Task<ActionResult<SubscriptionRunResDto>> RunNow(string projectId, string id)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        var result = await _service.RunNowAsync(pid, sid, userId, false);
        return Ok(result);
    }

    [HttpPost("{id}/test")]
    public async Task<ActionResult<SubscriptionRunResDto>> TestRun(string projectId, string id)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        var result = await _service.RunNowAsync(pid, sid, userId, true);
        return Ok(result);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string projectId, string id)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        await _service.DeleteAsync(pid, sid, userId);
        return Ok();
    }

    [HttpGet("{id}/runs")]
    public async Task<ActionResult<PagedResult<SubscriptionRunResDto>>> GetRuns(
        string projectId,
        string id,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(id);
        var result = await _service.GetRunsAsync(pid, sid, userId, page, limit);
        return Ok(result);
    }
}

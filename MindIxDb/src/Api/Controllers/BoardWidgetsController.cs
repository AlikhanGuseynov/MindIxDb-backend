using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MindIxDb.Application.DTOs;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/organizations/{orgId}/boards/{boardId}/widgets")]
public class BoardWidgetsController : ControllerBase
{
    private readonly IBoardWidgetService _widgetService;
    private readonly IHashIdEncoder _hash;
    private readonly IUserService _userService;

    public BoardWidgetsController(IBoardWidgetService widgetService, IHashIdEncoder hash, IUserService userService)
    {
        _widgetService = widgetService;
        _hash = hash;
        _userService = userService;
    }

    [HttpGet("unplaced")]
    public async Task<ActionResult<List<BoardWidgetResDto>>> GetUnplaced(string orgId, string boardId)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var result = await _widgetService.GetUnplacedAsync(organizationId, bid, userId);
        return Ok(result);
    }

    [HttpPost("text")]
    public async Task<ActionResult<BoardWidgetResDto>> CreateText(string orgId, string boardId, [FromBody] CreateTextWidgetReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var result = await _widgetService.CreateTextAsync(organizationId, bid, dto, userId);
        return Ok(result);
    }

    [HttpPost("from-message")]
    public async Task<ActionResult<BoardWidgetResDto>> SendFromMessage(
        string orgId,
        string boardId,
        [FromBody] SendFromMessageReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var result = await _widgetService.SendFromMessageAsync(organizationId, bid, dto, userId);
        return Ok(result);
    }

    [HttpPost("{widgetId}/place")]
    public async Task<ActionResult<BoardWidgetResDto>> Place(
        string orgId,
        string boardId,
        string widgetId,
        [FromBody] PlaceWidgetReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var wid = _hash.Decode(widgetId);
        var result = await _widgetService.PlaceAsync(organizationId, bid, wid, dto, userId);
        return Ok(result);
    }

    [HttpPut("layout")]
    public async Task<IActionResult> UpdateLayout(string orgId, string boardId, [FromBody] UpdateLayoutBatchReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        await _widgetService.UpdateLayoutBatchAsync(organizationId, bid, dto, userId);
        return NoContent();
    }

    [HttpPut("{widgetId}/text")]
    public async Task<ActionResult<BoardWidgetResDto>> UpdateText(
        string orgId,
        string boardId,
        string widgetId,
        [FromBody] UpdateTextWidgetReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var wid = _hash.Decode(widgetId);
        var result = await _widgetService.UpdateTextAsync(organizationId, bid, wid, dto, userId);
        return Ok(result);
    }

    [HttpPut("{widgetId}/title")]
    public async Task<ActionResult<BoardWidgetResDto>> UpdateTitle(
        string orgId,
        string boardId,
        string widgetId,
        [FromBody] UpdateWidgetTitleReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var wid = _hash.Decode(widgetId);
        var result = await _widgetService.UpdateTitleAsync(organizationId, bid, wid, dto, userId);
        return Ok(result);
    }

    [HttpDelete("{widgetId}")]
    public async Task<IActionResult> Delete(string orgId, string boardId, string widgetId)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var wid = _hash.Decode(widgetId);
        await _widgetService.DeleteAsync(organizationId, bid, wid, userId);
        return NoContent();
    }
}

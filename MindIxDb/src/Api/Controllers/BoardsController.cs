using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MindIxDb.Application.DTOs;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/organizations/{orgId}/boards")]
public class BoardsController : ControllerBase
{
    private readonly IBoardService _boardService;
    private readonly IHashIdEncoder _hash;
    private readonly IUserService _userService;

    public BoardsController(IBoardService boardService, IHashIdEncoder hash, IUserService userService)
    {
        _boardService = boardService;
        _hash = hash;
        _userService = userService;
    }

    [HttpGet]
    public async Task<ActionResult<List<BoardResDto>>> List(string orgId, [FromQuery] string? query)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var result = await _boardService.GetListAsync(organizationId, userId, query);
        return Ok(result);
    }

    [HttpPost]
    public async Task<ActionResult<BoardResDto>> Create(string orgId, [FromBody] CreateBoardReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var result = await _boardService.CreateAsync(organizationId, dto, userId);
        return Ok(result);
    }

    [HttpGet("{boardId}")]
    public async Task<ActionResult<BoardDetailsResDto>> Get(string orgId, string boardId)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var result = await _boardService.GetByIdAsync(organizationId, bid, userId);
        return Ok(result);
    }

    [HttpPut("{boardId}")]
    public async Task<ActionResult<BoardResDto>> Update(string orgId, string boardId, [FromBody] UpdateBoardReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var result = await _boardService.UpdateAsync(organizationId, bid, dto, userId);
        return Ok(result);
    }

    [HttpPut("{boardId}/public")]
    public async Task<ActionResult<BoardResDto>> UpdatePublic(string orgId, string boardId, [FromBody] UpdateBoardPublicReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        var result = await _boardService.UpdatePublicAsync(organizationId, bid, dto, userId);
        return Ok(result);
    }

    [HttpDelete("{boardId}")]
    public async Task<IActionResult> Delete(string orgId, string boardId)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hash.Decode(orgId);
        var bid = _hash.Decode(boardId);
        await _boardService.DeleteAsync(organizationId, bid, userId);
        return NoContent();
    }
}

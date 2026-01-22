using Microsoft.AspNetCore.Mvc;
using MindIxDb.Application.DTOs;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Api.Controllers;

[ApiController]
[Route("api/public/boards")]
public class PublicBoardsController : ControllerBase
{
    private readonly IBoardService _boardService;
    private readonly IBoardWidgetService _widgetService;

    public PublicBoardsController(IBoardService boardService, IBoardWidgetService widgetService)
    {
        _boardService = boardService;
        _widgetService = widgetService;
    }

    [HttpGet("{token}")]
    public async Task<ActionResult<BoardDetailsResDto>> Get(string token)
    {
        var result = await _boardService.GetPublicByTokenAsync(token);
        return Ok(result);
    }

    [HttpPut("{token}/widgets/layout")]
    public async Task<IActionResult> UpdateLayout(string token, [FromBody] UpdateLayoutBatchReqDto dto)
    {
        await _widgetService.UpdateLayoutBatchPublicAsync(token, dto);
        return NoContent();
    }
}

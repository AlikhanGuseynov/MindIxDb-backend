using Microsoft.AspNetCore.Mvc;
using MindIxDb.Application.DTOs;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Api.Controllers;

[ApiController]
[Route("api/public/boards")]
public class PublicBoardsController : ControllerBase
{
    private readonly IBoardService _boardService;

    public PublicBoardsController(IBoardService boardService)
    {
        _boardService = boardService;
    }

    [HttpGet("{token}")]
    public async Task<ActionResult<BoardDetailsResDto>> Get(string token)
    {
        var result = await _boardService.GetPublicByTokenAsync(token);
        return Ok(result);
    }
}

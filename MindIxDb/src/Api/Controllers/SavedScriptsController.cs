using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/projects/{projectId}/scripts")]
public class SavedScriptsController : ControllerBase
{
    private readonly IHashIdEncoder _hash;
    private readonly IScriptService _service;
    private readonly IUserService _userService;

    public SavedScriptsController(IScriptService service, IHashIdEncoder hash, IUserService userService)
    {
        _service = service;
        _hash = hash;
        _userService = userService;
    }

    [HttpPost]
    public async Task<ActionResult<CreateSavedScriptResDto>> Create(string projectId, CreateSavedScriptReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.CreateAsync(pid, dto, userId);
        return Ok(result);
    }

    [HttpGet("{scriptId}")]
    public async Task<ActionResult<CreateSavedScriptResDto>> Get(string projectId, string scriptId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(scriptId);
        var result = await _service.GetByIdAsync(pid, sid, userId);
        return Ok(result);
    }

    [HttpPatch("{scriptId}")]
    public async Task<ActionResult<UpdateSavedScriptResDto>> Update(
        string projectId,
        string scriptId,
        UpdateSavedScriptReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(scriptId);
        var result = await _service.UpdateMetadataAsync(pid, sid, dto, userId);
        return Ok(result);
    }

    [HttpPost("{scriptId}/run")]
    public async Task<ActionResult<RunSavedScriptResDto>> Run(
        string projectId,
        string scriptId,
        RunSavedScriptReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(scriptId);
        var result = await _service.RunAsync(pid, sid, dto, userId);
        return Ok(result);
    }

    [HttpGet("search")]
    public async Task<ActionResult<SearchSavedScriptsResDto>> Search(
        string projectId,
        [FromQuery] string? query,
        [FromQuery] int limit = 10)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var result = await _service.SearchAutocompleteAsync(pid, new SearchSavedScriptsReqDto
        {
            Query = query,
            Limit = limit
        }, userId);
        return Ok(result);
    }

    [HttpPost("{scriptId}/share")]
    public async Task<ActionResult<ShareSavedScriptResDto>> Share(
        string projectId,
        string scriptId,
        ShareSavedScriptReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var sid = _hash.Decode(scriptId);
        var result = await _service.ShareAsync(pid, sid, dto, userId);
        return Ok(result);
    }

    [HttpGet("/api/scripts/overview")]
    public async Task<ActionResult<List<ScriptOverviewItemResDto>>> Overview(
        [FromQuery] string? query,
        [FromQuery] string? projectId,
        [FromQuery] int limitPerProject = 50)
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _service.GetOverviewAsync(userId, new GetScriptsOverviewReqDto
        {
            Query = query,
            ProjectId = projectId,
            LimitPerProject = limitPerProject
        });

        return Ok(result);
    }
}

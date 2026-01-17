using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MindIxDb.Application.DTOs;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/projects")]
public class ProjectsController : ControllerBase
{
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hash;
    private readonly IProjectService _projectService;
    private readonly IUserService _userService;

    public ProjectsController(
        IProjectService projectService,
        IAccessGuard accessGuard,
        IUserService userService,
        IHashIdEncoder hash
    )
    {
        _projectService = projectService;
        _accessGuard = accessGuard;
        _userService = userService;
        _hash = hash;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateProjectReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var project = await _projectService.CreateAsync(dto, userId);
        return Ok(project);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(string id)
    {
        var projectId = _hash.Decode(id);
        var userId = _userService.GetCurrentUserId();
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var project = await _projectService.GetByIdAsync(projectId);
        return Ok(project);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] CreateProjectReqDto dto)
    {
        var projectId = _hash.Decode(id);
        var userId = _userService.GetCurrentUserId();
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        await _projectService.UpdateAsync(projectId, dto);
        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        var projectId = _hash.Decode(id);
        var userId = _userService.GetCurrentUserId();
        await _accessGuard.EnsureProjectOwner(projectId, userId);
        await _projectService.DeleteAsync(projectId);
        return NoContent();
    }

    [HttpGet("by-organization/{orgId}")]
    public async Task<IActionResult> GetByOrganization(string orgId)
    {
        var userId = _userService.GetCurrentUserId();
        var id = _hash.Decode(orgId);
        await _accessGuard.EnsureOrganizationAccess(id, userId);
        var list = await _projectService.GetAllByOrganizationAsync(id);
        return Ok(list);
    }
}

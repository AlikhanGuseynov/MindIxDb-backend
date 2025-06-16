// Api/Controllers/OrganizationsController.cs

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[Authorize]
[ApiController]
[Route("api/organizations")]
public class OrganizationsController : ControllerBase
{
    private readonly IOrganizationService _service;
    private readonly IUserService _userService;

    public OrganizationsController(IOrganizationService service, IUserService userService)
    {
        _service = service;
        _userService = userService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _service.GetAllForUserAsync(userId);
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id)
    {
        var result = await _service.GetByIdAsync(id);
        return Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] OrganizationReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _service.CreateAsync(dto, userId);
        return Ok(result);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] OrganizationReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _service.UpdateAsync(id, dto, userId);
        return Ok(result);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        var userId = _userService.GetCurrentUserId();
        await _service.DeleteAsync(id, userId);
        return NoContent();
    }
}
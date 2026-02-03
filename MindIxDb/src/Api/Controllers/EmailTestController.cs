using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MindIxDb.Api.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/email/test")]
public class EmailTestController : ControllerBase
{
    private readonly AuthEmailService _authEmailService;
    private readonly IWebHostEnvironment _environment;
    private readonly IConfiguration _configuration;

    public EmailTestController(
        AuthEmailService authEmailService,
        IWebHostEnvironment environment,
        IConfiguration configuration)
    {
        _authEmailService = authEmailService;
        _environment = environment;
        _configuration = configuration;
    }

    [HttpPost]
    public async Task<IActionResult> Send([FromBody] EmailTestReqDto dto, CancellationToken ct)
    {
        var isTestEnabled = _configuration.GetValue<bool>("Email:IsEmailTestEnabled");
        if (!_environment.IsDevelopment() && !isTestEnabled)
        {
            return NotFound();
        }

        const string otpCode = "123456";
        const string magicLink = "https://localhost:4200/auth/verify?code=123456";
        await _authEmailService.SendOtpAsync(dto.To, otpCode, magicLink, ct);
        return Ok(new { sent = true });
    }
}

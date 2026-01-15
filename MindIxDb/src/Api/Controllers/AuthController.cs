using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _auth;

    public AuthController(IAuthService auth)
    {
        _auth = auth;
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterReqDto dto)
    {
        return Ok(await _auth.RegisterAsync(dto));
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginReqDto dto)
    {
        return Ok(await _auth.LoginAsync(dto));
    }

    [HttpPost("refresh-token")]
    public async Task<IActionResult> RefreshToken(RefreshTokenReqDto dto)
    {
        return Ok(await _auth.RefreshTokenAsync(dto));
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordReqDto dto)
    {
        await _auth.RequestPasswordResetAsync(dto);
        return Ok();
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(UpdatePasswordReqDto dto)
    {
        await _auth.ResetPasswordAsync(dto);
        return Ok();
    }
}

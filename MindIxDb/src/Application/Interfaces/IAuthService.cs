using Microsoft.AspNetCore.Identity.Data;

public interface IAuthService
{
    Task<AuthResDto> RegisterAsync(RegisterReqDto dto);
    Task<AuthResDto> LoginAsync(LoginReqDto dto);
    Task RequestPasswordResetAsync(ForgotPasswordReqDto dto);
    Task ResetPasswordAsync(UpdatePasswordReqDto dto);
}
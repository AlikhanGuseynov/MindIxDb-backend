public interface IAuthService
{
    Task<AuthResDto> RegisterAsync(RegisterReqDto dto);
    Task<AuthResDto> LoginAsync(LoginReqDto dto);
    Task<AuthResDto> RefreshTokenAsync(RefreshTokenReqDto dto);
    Task RequestPasswordResetAsync(ForgotPasswordReqDto dto);
    Task VerifyResetCodeAsync(VerifyResetCodeReqDto dto);
    Task ResetPasswordByCodeAsync(ResetPasswordByCodeReqDto dto);
    Task ResetPasswordAsync(UpdatePasswordReqDto dto);
}

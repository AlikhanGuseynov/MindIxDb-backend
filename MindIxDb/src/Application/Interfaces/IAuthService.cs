public interface IAuthService
{
    Task<RegistrationPendingResDto> RegisterAsync(RegisterReqDto dto);
    Task<AuthResDto> LoginAsync(LoginReqDto dto);
    Task<AuthResDto> RefreshTokenAsync(RefreshTokenReqDto dto);
    Task<AuthResDto> ConfirmEmailAsync(ConfirmEmailReqDto dto);
    Task ResendConfirmEmailAsync(ResendConfirmEmailReqDto dto);
    Task RequestPasswordResetAsync(ForgotPasswordReqDto dto);
    Task VerifyResetCodeAsync(VerifyResetCodeReqDto dto);
    Task ResetPasswordByCodeAsync(ResetPasswordByCodeReqDto dto);
    Task ResetPasswordAsync(UpdatePasswordReqDto dto);
}

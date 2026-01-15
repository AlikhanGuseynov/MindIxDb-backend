public class AuthService : IAuthService
{
    private readonly ITokenService _tokenService;
    private readonly IUserRepository _users;
    private readonly IRefreshTokenRepository _refreshTokens;

    public AuthService(
        IUserRepository users,
        ITokenService tokenService,
        IRefreshTokenRepository refreshTokens)
    {
        _users = users;
        _tokenService = tokenService;
        _refreshTokens = refreshTokens;
    }

    public async Task<AuthResDto> RegisterAsync(RegisterReqDto dto)
    {
        Console.WriteLine("1");
        var exists = await _users.ExistsByEmailAsync(dto.Email);
        if (exists) throw new CustomException(ErrorCode.UserAlreadyExists);
        Console.WriteLine("2");

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = dto.Email,
            Name = dto.Name,
            Surname = dto.Surname,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        Console.WriteLine("3");

        await _users.CreateAsync(user);

        Console.WriteLine("4");

        return await BuildAuthResponseAsync(user);
    }

    public async Task<AuthResDto> LoginAsync(LoginReqDto dto)
    {
        var user = await _users.GetByEmailAsync(dto.Email)
                   ?? throw new CustomException(ErrorCode.InvalidCredentials);

        if (!BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
            throw new CustomException(ErrorCode.InvalidCredentials);

        return await BuildAuthResponseAsync(user);
    }

    public async Task<AuthResDto> RefreshTokenAsync(RefreshTokenReqDto dto)
    {
        var storedToken = await _refreshTokens.GetByTokenAsync(dto.RefreshToken);
        if (storedToken == null || storedToken.RevokedAt != null || storedToken.ExpiresAt <= DateTime.UtcNow)
            throw new CustomException(ErrorCode.InvalidCredentials);

        storedToken.RevokedAt = DateTime.UtcNow;
        await _refreshTokens.UpdateAsync(storedToken);

        var user = await _users.GetByIdAsync(storedToken.UserId)
                   ?? throw new CustomException(ErrorCode.UserNotFound);

        return await BuildAuthResponseAsync(user, revokeExisting: false);
    }

    public async Task RequestPasswordResetAsync(ForgotPasswordReqDto dto)
    {
        // TODO: ???????????: ????? ???????????? ? ????????? ?????? ?? email
        var user = await _users.GetByEmailAsync(dto.Email);
        if (user == null) return; // ?? ????? ??????? email

        // ????? ????????? token + email ????? email-??????
    }

    public async Task ResetPasswordAsync(UpdatePasswordReqDto dto)
    {
        var user = await _users.GetByEmailAsync(dto.Email)
                   ?? throw new CustomException(ErrorCode.UserNotFound);

        if (!BCrypt.Net.BCrypt.Verify(dto.OldPassword, user.PasswordHash))
            throw new CustomException(ErrorCode.InvalidCredentials);

        if (BCrypt.Net.BCrypt.Verify(dto.NewPassword, user.PasswordHash))
            throw new CustomException(ErrorCode.CustomText, "New password must differ from old password.");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;

        await _users.UpdateAsync(user);
    }

    private async Task<AuthResDto> BuildAuthResponseAsync(User user, bool revokeExisting = true)
    {
        if (revokeExisting)
        {
            await _refreshTokens.RevokeByUserAsync(user.Id);
        }

        var refreshToken = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Token = _tokenService.GenerateRefreshToken(),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(30)
        };

        await _refreshTokens.CreateAsync(refreshToken);

        return new AuthResDto
        {
            Email = user.Email,
            Name = user.Name,
            Token = _tokenService.GenerateJwt(user),
            RefreshToken = refreshToken.Token
        };
    }
}


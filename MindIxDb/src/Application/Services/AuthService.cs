using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

public class AuthService : IAuthService
{
    private const int PasswordResetMaxAttempts = 5;
    private static readonly TimeSpan PasswordResetTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ForgotPasswordRateLimitWindow = TimeSpan.FromMinutes(5);
    private const int ForgotPasswordRateLimitMaxRequests = 3;

    private readonly ITokenService _tokenService;
    private readonly IUserRepository _users;
    private readonly IRefreshTokenRepository _refreshTokens;
    private readonly IPasswordResetCodeRepository _passwordResetCodes;
    private readonly AuthEmailService _authEmailService;
    private readonly IMemoryCache _cache;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<AuthService> _logger;
    private readonly string _frontendBaseUrl;

    public AuthService(
        IUserRepository users,
        ITokenService tokenService,
        IRefreshTokenRepository refreshTokens,
        IPasswordResetCodeRepository passwordResetCodes,
        AuthEmailService authEmailService,
        IMemoryCache cache,
        IHttpContextAccessor httpContextAccessor,
        IConfiguration configuration,
        ILogger<AuthService> logger)
    {
        _users = users;
        _tokenService = tokenService;
        _refreshTokens = refreshTokens;
        _passwordResetCodes = passwordResetCodes;
        _authEmailService = authEmailService;
        _cache = cache;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        _frontendBaseUrl = configuration["System:FrontendBaseUrl"]?.TrimEnd('/')
                          ?? configuration["System:BaseUrl"]?.TrimEnd('/')
                          ?? "http://localhost:4200";
    }

    public async Task<AuthResDto> RegisterAsync(RegisterReqDto dto)
    {
        var exists = await _users.ExistsByEmailAsync(dto.Email);
        if (exists) throw new CustomException(ErrorCode.UserAlreadyExists);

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

        await _users.CreateAsync(user);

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
        var user = await _users.GetByEmailAsync(dto.Email);
        if (user == null)
        {
            return;
        }

        var ip = GetRequestIp();
        if (IsForgotPasswordRateLimited(dto.Email, ip))
        {
            _logger.LogWarning("Password reset rate limited for {Email} from {Ip}", dto.Email, ip);
            return;
        }

        var now = DateTime.UtcNow;
        await _passwordResetCodes.InvalidateActiveByUserAsync(user.Id, now);

        var code = GenerateResetCode();
        var codeHash = HashResetCode(user.Id, code);

        var resetCode = new PasswordResetCode
        {
            UserId = user.Id,
            CodeHash = codeHash,
            ExpiresAt = now.Add(PasswordResetTtl),
            CreatedAt = now,
            Attempts = 0,
            RequestedIp = ip,
            RequestedUa = GetRequestUserAgent()
        };

        await _passwordResetCodes.CreateAsync(resetCode);

        var magicLink = BuildResetLink(user.Email, code);
        await _authEmailService.SendPasswordResetAsync(user.Email, code, magicLink, CancellationToken.None);
        _logger.LogInformation("Password reset code sent for user {UserId}", user.Id);
    }

    public async Task VerifyResetCodeAsync(VerifyResetCodeReqDto dto)
    {
        var user = await _users.GetByEmailAsync(dto.Email);
        if (user == null)
        {
            throw new CustomException(ErrorCode.PasswordResetCodeInvalid);
        }

        await ValidateResetCodeAsync(user, dto.Code, markUsed: false);
        _logger.LogInformation("Password reset code verified for user {UserId}", user.Id);
    }

    public async Task ResetPasswordByCodeAsync(ResetPasswordByCodeReqDto dto)
    {
        var user = await _users.GetByEmailAsync(dto.Email);
        if (user == null)
        {
            throw new CustomException(ErrorCode.PasswordResetCodeInvalid);
        }

        ValidateNewPassword(user, dto.NewPassword);

        await ValidateResetCodeAsync(user, dto.Code, markUsed: true);

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        await _users.UpdateAsync(user);

        await _refreshTokens.RevokeByUserAsync(user.Id);
        _logger.LogInformation("Password reset completed for user {UserId}", user.Id);
    }

    public async Task ResetPasswordAsync(UpdatePasswordReqDto dto)
    {
        var user = await _users.GetByEmailAsync(dto.Email)
                   ?? throw new CustomException(ErrorCode.UserNotFound);

        if (!BCrypt.Net.BCrypt.Verify(dto.OldPassword, user.PasswordHash))
            throw new CustomException(ErrorCode.InvalidCredentials);

        ValidateNewPassword(user, dto.NewPassword);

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

    private async Task<PasswordResetCode> ValidateResetCodeAsync(User user, string code, bool markUsed)
    {
        var now = DateTime.UtcNow;
        var codeHash = HashResetCode(user.Id, code);
        var resetCode = await _passwordResetCodes.GetByUserAndCodeHashAsync(user.Id, codeHash);

        if (resetCode == null)
        {
            await HandleInvalidResetCodeAttemptAsync(user, now);
            throw new CustomException(ErrorCode.PasswordResetCodeInvalid);
        }

        if (resetCode.UsedAt != null)
        {
            throw new CustomException(ErrorCode.PasswordResetCodeUsed);
        }

        if (resetCode.ExpiresAt <= now)
        {
            throw new CustomException(ErrorCode.PasswordResetCodeExpired);
        }

        if (resetCode.Attempts >= PasswordResetMaxAttempts)
        {
            throw new CustomException(ErrorCode.PasswordResetAttemptsExceeded);
        }

        resetCode.Attempts += 1;
        resetCode.LastAttemptAt = now;
        if (markUsed)
        {
            resetCode.UsedAt = now;
        }

        await _passwordResetCodes.UpdateAsync(resetCode);
        return resetCode;
    }

    private async Task HandleInvalidResetCodeAttemptAsync(User user, DateTime now)
    {
        var latest = await _passwordResetCodes.GetLatestActiveByUserAsync(user.Id, now);
        if (latest == null)
        {
            throw new CustomException(ErrorCode.PasswordResetCodeInvalid);
        }

        latest.Attempts += 1;
        latest.LastAttemptAt = now;
        await _passwordResetCodes.UpdateAsync(latest);

        if (latest.Attempts >= PasswordResetMaxAttempts)
        {
            throw new CustomException(ErrorCode.PasswordResetAttemptsExceeded);
        }

        throw new CustomException(ErrorCode.PasswordResetCodeInvalid);
    }

    private static string GenerateResetCode()
    {
        var value = RandomNumberGenerator.GetInt32(0, 1_000_000);
        return value.ToString("D6");
    }

    private static string HashResetCode(Guid userId, string code)
    {
        var raw = $"{userId}:{code}";
        var bytes = Encoding.UTF8.GetBytes(raw);
        var hash = SHA256.HashData(bytes);
        return Convert.ToBase64String(hash);
    }

    private void ValidateNewPassword(User user, string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
        {
            throw new CustomException(ErrorCode.PasswordTooWeak);
        }

        if (BCrypt.Net.BCrypt.Verify(newPassword, user.PasswordHash))
        {
            throw new CustomException(ErrorCode.PasswordSameAsOld);
        }
    }

    private string BuildResetLink(string email, string code)
    {
        var baseUrl = _frontendBaseUrl.TrimEnd('/');
        var encodedEmail = Uri.EscapeDataString(email);
        var encodedCode = Uri.EscapeDataString(code);
        return $"{baseUrl}/auth/reset-password?email={encodedEmail}&code={encodedCode}";
    }

    private string? GetRequestIp()
    {
        return _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    }

    private string? GetRequestUserAgent()
    {
        return _httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();
    }

    private bool IsForgotPasswordRateLimited(string email, string? ip)
    {
        var key = $"pwd-reset:{email}:{ip ?? "unknown"}";
        if (!_cache.TryGetValue(key, out int current))
        {
            _cache.Set(key, 1, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = ForgotPasswordRateLimitWindow
            });
            return false;
        }

        if (current >= ForgotPasswordRateLimitMaxRequests)
        {
            return true;
        }

        _cache.Set(key, current + 1, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ForgotPasswordRateLimitWindow
        });
        return false;
    }
}

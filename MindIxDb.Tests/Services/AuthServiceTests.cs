using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;

public class AuthServiceTests
{
    private static AuthService CreateService(
        AppDbContext db,
        FakeEmailSender emailSender,
        DefaultHttpContext httpContext)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "MindIxDb",
                ["Jwt:Audience"] = "MindIxDbAudience",
                ["Jwt:SecretKey"] = "test_secret_key_1234567890",
                ["Jwt:AccessTokenLifetimeMinutes"] = "60",
                ["Jwt:RefreshTokenLifetimeDays"] = "7",
                ["System:FrontendBaseUrl"] = "http://localhost:4200"
            })
            .Build();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };
        var tokenService = new TokenService(config);
        var userRepo = new UserRepository(db);
        var refreshRepo = new RefreshTokenRepository(db);
        var resetRepo = new PasswordResetCodeRepository(db);
        var confirmRepo = new EmailConfirmationCodeRepository(db);
        var templateProvider = new FakeEmailTemplateProvider();
        var renderer = new EmailTemplateRenderer();
        var authEmailService = new AuthEmailService(emailSender, templateProvider, renderer, new TestLogger<AuthEmailService>());

        return new AuthService(
            userRepo,
            tokenService,
            refreshRepo,
            resetRepo,
            confirmRepo,
            authEmailService,
            cache,
            httpAccessor,
            config,
            new TestLogger<AuthService>());
    }

    private static DefaultHttpContext CreateHttpContext(Guid? userId = null)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("127.0.0.1");
        context.Request.Headers.UserAgent = "tests";

        if (userId.HasValue)
        {
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString())
            }, "TestAuth");
            context.User = new ClaimsPrincipal(identity);
        }

        return context;
    }

    private static string ExtractOtp(EmailMessage message)
    {
        var match = Regex.Match(message.TextBody ?? string.Empty, @"\b\d{6}\b");
        if (!match.Success)
        {
            match = Regex.Match(message.HtmlBody, @"\b\d{6}\b");
        }

        return match.Success ? match.Value : string.Empty;
    }

    private static string HashResetCode(Guid userId, string code)
    {
        var raw = $"{userId}:{code}";
        var bytes = System.Text.Encoding.UTF8.GetBytes(raw);
        var hash = System.Security.Cryptography.SHA256.HashData(bytes);
        return Convert.ToBase64String(hash);
    }

    [Fact]
    public async Task Register_CreatesUserWithEmailUnconfirmed_AndSendsOtp()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var service = CreateService(db, emailSender, CreateHttpContext());

        var result = await service.RegisterAsync(new RegisterReqDto
        {
            Email = "user@example.com",
            Name = "Test",
            Surname = "User",
            Password = "password123"
        });

        var user = await db.Users.FirstAsync();
        Assert.False(user.EmailConfirmed);
        Assert.True(result.RequiresEmailConfirmation);
        Assert.Single(db.EmailConfirmationCodes);
        Assert.Single(emailSender.Messages);
    }

    [Fact]
    public async Task ConfirmEmail_SetsConfirmedAndReturnsTokens()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var service = CreateService(db, emailSender, CreateHttpContext());

        await service.RegisterAsync(new RegisterReqDto
        {
            Email = "confirm@example.com",
            Name = "Confirm",
            Surname = "User",
            Password = "password123"
        });

        var code = ExtractOtp(emailSender.Messages.Last());
        var result = await service.ConfirmEmailAsync(new ConfirmEmailReqDto
        {
            Email = "confirm@example.com",
            Code = code
        });

        var user = await db.Users.FirstAsync();
        Assert.True(user.EmailConfirmed);
        Assert.NotNull(user.EmailConfirmedAt);
        Assert.False(string.IsNullOrWhiteSpace(result.Token));
        Assert.False(string.IsNullOrWhiteSpace(result.RefreshToken));
    }

    [Fact]
    public async Task Login_WhenEmailNotConfirmed_ReturnsError()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var service = CreateService(db, emailSender, CreateHttpContext());

        await service.RegisterAsync(new RegisterReqDto
        {
            Email = "pending@example.com",
            Name = "Pending",
            Surname = "User",
            Password = "password123"
        });

        var ex = await Assert.ThrowsAsync<CustomException>(() => service.LoginAsync(new LoginReqDto
        {
            Email = "pending@example.com",
            Password = "password123"
        }));

        Assert.Equal(ErrorCode.EmailNotConfirmed, ex.Errors.First().Code);
    }

    [Fact]
    public async Task ResendConfirmEmail_RateLimited()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var service = CreateService(db, emailSender, CreateHttpContext());

        await service.RegisterAsync(new RegisterReqDto
        {
            Email = "rate@example.com",
            Name = "Rate",
            Surname = "Limit",
            Password = "password123"
        });

        await service.ResendConfirmEmailAsync(new ResendConfirmEmailReqDto { Email = "rate@example.com" });
        await service.ResendConfirmEmailAsync(new ResendConfirmEmailReqDto { Email = "rate@example.com" });
        await service.ResendConfirmEmailAsync(new ResendConfirmEmailReqDto { Email = "rate@example.com" });

        var ex = await Assert.ThrowsAsync<CustomException>(() =>
            service.ResendConfirmEmailAsync(new ResendConfirmEmailReqDto { Email = "rate@example.com" }));

        Assert.Equal(ErrorCode.EmailConfirmationRateLimited, ex.Errors.First().Code);
    }

    [Fact]
    public async Task ForgotPassword_RateLimited_DoesNotCreateMoreCodes()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var service = CreateService(db, emailSender, CreateHttpContext());

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "forgot@example.com",
            Name = "Forgot",
            Surname = "User",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("password123"),
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        await service.RequestPasswordResetAsync(new ForgotPasswordReqDto { Email = "forgot@example.com" });
        await service.RequestPasswordResetAsync(new ForgotPasswordReqDto { Email = "forgot@example.com" });
        await service.RequestPasswordResetAsync(new ForgotPasswordReqDto { Email = "forgot@example.com" });
        await service.RequestPasswordResetAsync(new ForgotPasswordReqDto { Email = "forgot@example.com" });

        Assert.Equal(3, db.PasswordResetCodes.Count());
    }

    [Fact]
    public async Task ResetByCode_InvalidExpiredOrUsed()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var service = CreateService(db, emailSender, CreateHttpContext());

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "reset@example.com",
            Name = "Reset",
            Surname = "User",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("password123"),
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var code = "123456";
        db.PasswordResetCodes.Add(new PasswordResetCode
        {
            UserId = user.Id,
            CodeHash = HashResetCode(user.Id, code),
            ExpiresAt = DateTime.UtcNow.AddMinutes(15),
            CreatedAt = DateTime.UtcNow,
            Attempts = 0
        });
        await db.SaveChangesAsync();

        var invalidEx = await Assert.ThrowsAsync<CustomException>(() =>
            service.ResetPasswordByCodeAsync(new ResetPasswordByCodeReqDto
            {
                Email = "reset@example.com",
                Code = "000000",
                NewPassword = "newpassword123"
            }));
        Assert.Equal(ErrorCode.PasswordResetCodeInvalid, invalidEx.Errors.First().Code);

        db.PasswordResetCodes.Add(new PasswordResetCode
        {
            UserId = user.Id,
            CodeHash = HashResetCode(user.Id, "222222"),
            ExpiresAt = DateTime.UtcNow.AddMinutes(-1),
            CreatedAt = DateTime.UtcNow,
            Attempts = 0
        });
        await db.SaveChangesAsync();

        var expiredEx = await Assert.ThrowsAsync<CustomException>(() =>
            service.ResetPasswordByCodeAsync(new ResetPasswordByCodeReqDto
            {
                Email = "reset@example.com",
                Code = "222222",
                NewPassword = "newpassword123"
            }));
        Assert.Equal(ErrorCode.PasswordResetCodeExpired, expiredEx.Errors.First().Code);

        db.PasswordResetCodes.Add(new PasswordResetCode
        {
            UserId = user.Id,
            CodeHash = HashResetCode(user.Id, "333333"),
            ExpiresAt = DateTime.UtcNow.AddMinutes(15),
            CreatedAt = DateTime.UtcNow,
            Attempts = 0,
            UsedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var usedEx = await Assert.ThrowsAsync<CustomException>(() =>
            service.ResetPasswordByCodeAsync(new ResetPasswordByCodeReqDto
            {
                Email = "reset@example.com",
                Code = "333333",
                NewPassword = "newpassword123"
            }));
        Assert.Equal(ErrorCode.PasswordResetCodeUsed, usedEx.Errors.First().Code);
    }

    [Fact]
    public async Task RefreshReuseDetection_RevokesAllTokens()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var service = CreateService(db, emailSender, CreateHttpContext());

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "refresh@example.com",
            Name = "Refresh",
            Surname = "User",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("password123"),
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var login = await service.LoginAsync(new LoginReqDto
        {
            Email = "refresh@example.com",
            Password = "password123"
        });

        var refresh = await service.RefreshTokenAsync(new RefreshTokenReqDto
        {
            RefreshToken = login.RefreshToken
        });

        var reuseEx = await Assert.ThrowsAsync<CustomException>(() =>
            service.RefreshTokenAsync(new RefreshTokenReqDto { RefreshToken = login.RefreshToken }));

        Assert.Equal(ErrorCode.InvalidCredentials, reuseEx.Errors.First().Code);
        Assert.All(db.RefreshTokens.Where(rt => rt.UserId == user.Id), rt => Assert.NotNull(rt.RevokedAt));
        Assert.False(string.IsNullOrWhiteSpace(refresh.RefreshToken));
    }

    [Fact]
    public async Task ResetPassword_UsesClaimsUserId()
    {
        using var db = TestDbFactory.CreateContext();
        var emailSender = new FakeEmailSender();
        var userId = Guid.NewGuid();
        var httpContext = CreateHttpContext(userId);
        var service = CreateService(db, emailSender, httpContext);

        var user = new User
        {
            Id = userId,
            Email = "claims@example.com",
            Name = "Claims",
            Surname = "User",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("password123"),
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        await service.ResetPasswordAsync(new UpdatePasswordReqDto
        {
            Email = "ignored@example.com",
            OldPassword = "password123",
            NewPassword = "newpassword123"
        });

        var updated = await db.Users.FirstAsync();
        Assert.True(BCrypt.Net.BCrypt.Verify("newpassword123", updated.PasswordHash));
    }

    [Fact]
    public void ResetPasswordEndpoint_RequiresAuthorizeAttribute()
    {
        var method = typeof(AuthController).GetMethod("ResetPassword");
        var attributes = method?.GetCustomAttributes(typeof(AuthorizeAttribute), false);
        Assert.NotNull(attributes);
        Assert.True(attributes!.Any());
    }
}

public class FakeEmailSender : IEmailSender
{
    public List<EmailMessage> Messages { get; } = new();

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }
}

public class FakeEmailTemplateProvider : IEmailTemplateProvider
{
    public Task<string> GetTemplateAsync(string templateName, CancellationToken ct = default)
    {
        return Task.FromResult("<p>{{OTP_CODE}}</p><a href=\"{{MAGIC_LINK}}\">Link</a>");
    }
}

public class TestLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
{
    public IDisposable BeginScope<TState>(TState state) => new NoopDisposable();
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => false;
    public void Log<TState>(
        Microsoft.Extensions.Logging.LogLevel logLevel,
        Microsoft.Extensions.Logging.EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) { }

    private sealed class NoopDisposable : IDisposable
    {
        public void Dispose() { }
    }
}

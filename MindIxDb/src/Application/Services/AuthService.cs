public class AuthService : IAuthService
{
    private readonly ITokenService _tokenService;
    private readonly IUserRepository _users;

    public AuthService(IUserRepository users, ITokenService tokenService)
    {
        _users = users;
        _tokenService = tokenService;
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
            CreatedAt = DateTime.UtcNow
        };
        Console.WriteLine("3");

        await _users.CreateAsync(user);
        
        Console.WriteLine("4");
        
        return new AuthResDto
        {
            Email = user.Email,
            Name = user.Name,
            Token = _tokenService.GenerateJwt(user)
        };
    }

    public async Task<AuthResDto> LoginAsync(LoginReqDto dto)
    {
        var user = await _users.GetByEmailAsync(dto.Email)
                   ?? throw new CustomException(ErrorCode.UserAlreadyExists);

        if (!BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
            throw new CustomException(ErrorCode.InvalidCredentials);

        return new AuthResDto
        {
            Email = user.Email,
            Name = user.Name,
            Token = _tokenService.GenerateJwt(user)
        };
    }

    public async Task RequestPasswordResetAsync(ForgotPasswordReqDto dto)
    {
        // TODO: реализовать: найти пользователя и отправить ссылку на email
        var user = await _users.GetByEmailAsync(dto.Email);
        if (user == null) return; // не палим наличие email

        // можно отправить token + email через email-сервис
    }

    public async Task ResetPasswordAsync(UpdatePasswordReqDto dto)
    {
        // TODO: реализовать: найти пользователя и отправить ссылку на email
        var user = await _users.GetByEmailAsync(dto.Email);
        if (user == null) return; // не палим наличие email

        // можно отправить token + email через email-сервис
    }
}
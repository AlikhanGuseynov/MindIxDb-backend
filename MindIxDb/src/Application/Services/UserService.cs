// src/Application/Services/UserService.cs

using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;


public class UserService : IUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly AppDbContext _db;

    public UserService(IHttpContextAccessor httpContextAccessor, AppDbContext db)
    {
        _httpContextAccessor = httpContextAccessor;
        _db = db;
    }

    public Guid GetCurrentUserId()
    {
        var userIdStr = _httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userIdStr) || !Guid.TryParse(userIdStr, out var userId))
            throw new CustomException(ErrorCode.UserNotDFoundInIdentity);

        return userId;
    }



    public async Task<User> GetByIdAsync(long id)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null)
            throw new CustomException(ErrorCode.UserNotFound);

        return user;
    }

    public Task<User?> GetByEmailAsync(string email)
    {
        return _db.Users.FirstOrDefaultAsync(u => u.Email == email);
    }
}
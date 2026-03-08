using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using mindixdb.Infrastructure.DbContexts;

public class ProfileService : IProfileService
{
    private const long MaxAvatarBytes = 5 * 1024 * 1024;
    private static readonly Dictionary<string, string> AllowedAvatarTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp"
    };

    private static readonly HashSet<string> ValidThemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "light",
        "dark",
        "system"
    };

    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly string? _baseUrl;

    public ProfileService(AppDbContext db, IWebHostEnvironment env, IConfiguration configuration)
    {
        _db = db;
        _env = env;
        _baseUrl = configuration["System:BaseUrl"]?.TrimEnd('/');
    }

    public async Task<GetMyProfileResDto> GetMyProfileAsync(Guid userId)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
                   ?? throw new CustomException(ErrorCode.UserNotFound);

        return MapToGetProfile(user);
    }

    public async Task<UpdateMyProfileResDto> UpdateMyProfileAsync(Guid userId, UpdateMyProfileReqDto dto)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId)
                   ?? throw new CustomException(ErrorCode.UserNotFound);

        var changed = ApplyUpdates(user, dto);
        if (changed)
        {
            user.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        return MapToUpdateProfile(user);
    }

    public async Task<UploadMyAvatarResDto> UploadAvatarAsync(Guid userId, IFormFile file)
    {
        if (file == null || file.Length == 0)
            throw new CustomException(ErrorCode.CustomText, "Avatar file is required.");

        if (file.Length > MaxAvatarBytes)
            throw new CustomException(ErrorCode.CustomText, "Avatar file exceeds 5MB limit.");

        if (!AllowedAvatarTypes.TryGetValue(file.ContentType, out var extension))
            throw new CustomException(ErrorCode.CustomText, "Avatar file type must be jpg, png, or webp.");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId)
                   ?? throw new CustomException(ErrorCode.UserNotFound);

        var webRoot = GetWebRootPath();
        var directory = Path.Combine(webRoot, "uploads", "avatars", userId.ToString());
        Directory.CreateDirectory(directory);

        DeleteAvatarFile(user, webRoot);

        var fileName = $"{Guid.NewGuid():N}.{extension}";
        var filePath = Path.Combine(directory, fileName);

        await using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await file.CopyToAsync(stream);
        }

        var relativeUrl = $"/uploads/avatars/{userId}/{fileName}";
        user.AvatarUrl = relativeUrl;
        user.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return new UploadMyAvatarResDto { AvatarUrl = ToAbsoluteUrl(relativeUrl) ?? relativeUrl };
    }

    public async Task DeleteAvatarAsync(Guid userId)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId)
                   ?? throw new CustomException(ErrorCode.UserNotFound);

        if (string.IsNullOrWhiteSpace(user.AvatarUrl))
            return;

        var webRoot = GetWebRootPath();
        DeleteAvatarFile(user, webRoot);

        user.AvatarUrl = null;
        user.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
    }

    private bool ApplyUpdates(User user, UpdateMyProfileReqDto dto)
    {
        var changed = false;

        if (dto.Name != null)
        {
            user.Name = dto.Name.Trim();
            changed = true;
        }

        if (dto.Surname != null)
        {
            user.Surname = dto.Surname.Trim();
            changed = true;
        }

        if (dto.Timezone != null)
        {
            user.Timezone = dto.Timezone.Trim();
            changed = true;
        }

        if (dto.Language != null)
        {
            user.Language = dto.Language.Trim();
            changed = true;
        }

        if (dto.UiTheme != null)
        {
            var value = dto.UiTheme.Trim();
            if (!ValidThemes.Contains(value))
                throw new CustomException(ErrorCode.CustomText, "UiTheme must be light, dark, or system.");

            user.UiTheme = value.ToLowerInvariant();
            changed = true;
        }

        if (dto.JobTitle != null)
        {
            user.JobTitle = dto.JobTitle.Trim();
            changed = true;
        }

        if (dto.Company != null)
        {
            user.Company = dto.Company.Trim();
            changed = true;
        }

        if (dto.Bio != null)
        {
            user.Bio = dto.Bio.Trim();
            changed = true;
        }

        return changed;
    }

    private string GetWebRootPath()
    {
        var webRoot = _env.WebRootPath;
        if (string.IsNullOrWhiteSpace(webRoot))
        {
            webRoot = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        }

        Directory.CreateDirectory(webRoot);
        return webRoot;
    }

    private void DeleteAvatarFile(User user, string webRoot)
    {
        if (string.IsNullOrWhiteSpace(user.AvatarUrl))
            return;

        var avatarPath = user.AvatarUrl;
        if (Uri.TryCreate(user.AvatarUrl, UriKind.Absolute, out var absolute) &&
            absolute.Scheme.Equals(Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase))
        {
            avatarPath = absolute.LocalPath;
        }

        var relativePath = avatarPath.TrimStart('/', '\\')
            .Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(webRoot, relativePath));
        var rootPath = Path.GetFullPath(webRoot);

        if (!fullPath.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
            return;

        if (File.Exists(fullPath))
            File.Delete(fullPath);
    }

    private GetMyProfileResDto MapToGetProfile(User user)
    {
        return new GetMyProfileResDto
        {
            Id = user.Id,
            Email = user.Email,
            Name = user.Name,
            Surname = user.Surname,
            AvatarUrl = ToAbsoluteUrl(user.AvatarUrl),
            Timezone = user.Timezone,
            Language = user.Language,
            UiTheme = user.UiTheme,
            JobTitle = user.JobTitle,
            Company = user.Company,
            Bio = user.Bio,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
    }

    private UpdateMyProfileResDto MapToUpdateProfile(User user)
    {
        return new UpdateMyProfileResDto
        {
            Id = user.Id,
            Email = user.Email,
            Name = user.Name,
            Surname = user.Surname,
            AvatarUrl = ToAbsoluteUrl(user.AvatarUrl),
            Timezone = user.Timezone,
            Language = user.Language,
            UiTheme = user.UiTheme,
            JobTitle = user.JobTitle,
            Company = user.Company,
            Bio = user.Bio,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
    }

    private string? ToAbsoluteUrl(string? avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(avatarUrl))
            return null;

        if (Uri.TryCreate(avatarUrl, UriKind.Absolute, out var absolute))
        {
            if (absolute.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                absolute.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return absolute.ToString();
            }

            if (absolute.Scheme.Equals(Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase))
            {
                var relativeFromFile = absolute.LocalPath.Replace('\\', '/');
                var normalizedRelative = relativeFromFile.StartsWith("/")
                    ? relativeFromFile
                    : "/" + relativeFromFile;

                if (string.IsNullOrWhiteSpace(_baseUrl))
                    return normalizedRelative;

                return _baseUrl + normalizedRelative;
            }
        }

        if (string.IsNullOrWhiteSpace(_baseUrl))
            return avatarUrl;

        var relative = avatarUrl.StartsWith("/") ? avatarUrl : "/" + avatarUrl;
        return _baseUrl + relative;
    }
}

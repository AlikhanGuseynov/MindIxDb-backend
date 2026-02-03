using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class ChatService : IChatService
{
    private readonly AppDbContext _db;
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hashId;

    public ChatService(AppDbContext db, IAccessGuard accessGuard, IHashIdEncoder hashId
    )
    {
        _db = db;
        _accessGuard = accessGuard;
        _hashId = hashId;
    }

    public async Task<string> CreateAsync(Guid userId, CreateChatReqDto dto)
    {
        var projectId = _hashId.Decode(dto.ProjectId);

        var project = await _db.Projects
                          .AsNoTracking()
                          .FirstOrDefaultAsync(p => p.Id == projectId)
                      ?? throw new CustomException(ErrorCode.ProjectNotFound);

        var now = DateTime.UtcNow;


        var chat = new Chat
        {
            ProjectId = projectId,
            OwnerId = userId,
            Name = $"Чат — {project.Name} — {now:dd.MM.yyyy HH:mm}",
            AccessType = ChatAccessType.Private,
            CreatedAt = now
        };
        if (dto.DatabaseId != null)
        {
            var databaseId = _hashId.Decode(dto.DatabaseId);
            chat.DatabaseId = databaseId;
        }


        _db.Chats.Add(chat);
        await _db.SaveChangesAsync();

        return _hashId.Encode(chat.Id);
    }

    public async Task<ChatResDto> GetByIdAsync(long chatId, Guid userId)
    {
        var chat = await _db.Chats
                       .AsNoTracking()
                       .Include(c => c.Project)
                       .FirstOrDefaultAsync(c => c.Id == chatId)
                   ?? throw new CustomException(ErrorCode.ChatNotFound);

        if (chat.AccessType == ChatAccessType.Private && chat.OwnerId != userId)
            throw new CustomException(ErrorCode.Forbidden);

        if (chat.AccessType == ChatAccessType.Shared)
        {
            var hasAccess = await _db.SharedChatAccesses
                .AnyAsync(x => x.ChatId == chatId && x.UserId == userId);

            if (!hasAccess && chat.OwnerId != userId)
                throw new CustomException(ErrorCode.Forbidden);
        }

        return new ChatResDto
        {
            Id = _hashId.Encode(chat.Id),
            ProjectId = _hashId.Encode(chat.ProjectId),
            OrganizationId = _hashId.Encode(chat.Project.OrganizationId),
            DatabaseId = chat.DatabaseId.HasValue ? _hashId.Encode(chat.DatabaseId.Value) : null,
            Name = chat.Name,
            AccessType = chat.AccessType,
            CreatedAt = chat.CreatedAt
        };
    }

    public async Task<List<ChatResDto>> GetByOrganizationForUserAsync(
        long organizationId,
        Guid userId,
        int page,
        int limit,
        long? projectId,
        long? databaseId)
    {
        if (page < 1) page = 1;
        if (limit < 1) limit = 20;
        var offset = (page - 1) * limit;

        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var query = _db.Chats
            .AsNoTracking()
            .Include(c => c.Project)
            .Where(c => c.OwnerId == userId && c.Project.OrganizationId == organizationId);

        if (projectId.HasValue)
            query = query.Where(c => c.ProjectId == projectId.Value);

        if (databaseId.HasValue)
            query = query.Where(c => c.DatabaseId == databaseId.Value);

        var items = await query
            .OrderByDescending(c => c.CreatedAt)
            .Skip(offset)
            .Take(limit)
            .Select(chat => new ChatResDto
            {
                Id = _hashId.Encode(chat.Id),
                ProjectId = _hashId.Encode(chat.ProjectId),
                OrganizationId = _hashId.Encode(chat.Project.OrganizationId),
                DatabaseId = chat.DatabaseId.HasValue ? _hashId.Encode(chat.DatabaseId.Value) : null,
                Name = chat.Name,
                AccessType = chat.AccessType,
                CreatedAt = chat.CreatedAt
            })
            .ToListAsync();

        return items;
    }

    public async Task<List<UserChatListItemResDto>> GetAllForUserAsync(Guid userId, int page, int limit)
    {
        if (page < 1) page = 1;
        if (limit < 1) limit = 20;
        var offset = (page - 1) * limit;

        var items = await _db.Chats
            .AsNoTracking()
            .Include(c => c.Project)
                .ThenInclude(p => p.Organization)
            .Where(c => c.OwnerId == userId)
            .OrderByDescending(c => c.CreatedAt)
            .Skip(offset)
            .Take(limit)
            .Select(chat => new UserChatListItemResDto
            {
                Id = _hashId.Encode(chat.Id),
                Name = chat.Name,
                AccessType = chat.AccessType,
                CreatedAt = chat.CreatedAt,
                DatabaseId = chat.DatabaseId.HasValue ? _hashId.Encode(chat.DatabaseId.Value) : null,
                OrganizationId = _hashId.Encode(chat.Project.OrganizationId),
                OrganizationName = chat.Project.Organization.Name,
                ProjectId = _hashId.Encode(chat.ProjectId),
                ProjectName = chat.Project.Name
            })
            .ToListAsync();

        return items;
    }
}

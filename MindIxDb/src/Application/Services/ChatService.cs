using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class ChatService : IChatService
{
    private readonly AppDbContext _db;
    private readonly IHashIdEncoder _hashId;

    public ChatService(AppDbContext db, IHashIdEncoder hashId
    )
    {
        _db = db;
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
}
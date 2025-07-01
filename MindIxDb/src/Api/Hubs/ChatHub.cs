using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using mindixdb.Infrastructure.DbContexts;

[Authorize]
public class ChatHub : Hub
{
    private const string ChatGroupPrefix = "chat_";
    private readonly IHashIdEncoder _hashId;
    private readonly AppDbContext _db;
    public ChatHub(
        AppDbContext db,
        IHashIdEncoder hashId
        )
    {
        _hashId = hashId;
        _db = db;
    }

    public async Task JoinChatGroup(string hashChatId)
    {
        var chatId = _hashId.Decode(hashChatId);
        await Groups.AddToGroupAsync(Context.ConnectionId, ChatGroupPrefix + chatId);
    }

    public async Task LeaveChatGroup(long chatId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, ChatGroupPrefix + chatId);
    }

    public async Task SendMessage(string hashChatId, string text)
    {
        var chatId = _hashId.Decode(hashChatId);
        var userId = Context.UserIdentifier;
        var senderGuid = Guid.Parse(userId!);

        var message = new Message
        {
            Id = Guid.NewGuid(),
            ChatId = chatId,
            SenderId = senderGuid,
            Question = text,
            CreatedAt = DateTime.UtcNow
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();

        var dto = new
        {
            messageId = message.Id,
            chatId,
            senderId = senderGuid,
            question = text,
            createdAt = message.CreatedAt
        };

        await Clients.Group(ChatGroupPrefix + chatId).SendAsync("newMessage", dto);
    }
}
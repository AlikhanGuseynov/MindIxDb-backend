using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using mindixdb.Infrastructure.DbContexts;

[Authorize]
public class ChatHub : Hub
{
    private const string ChatGroupPrefix = "chat_";
    private readonly AppDbContext _db;
    private readonly IHashIdEncoder _hashId;
    private readonly IChatMessageProcessor _processor;

    public ChatHub(
        AppDbContext db,
        IHashIdEncoder hashId,
        IChatMessageProcessor processor
    )
    {
        _hashId = hashId;
        _db = db;
        _processor = processor;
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
        var userId = Guid.Parse(Context.UserIdentifier!);
        await _processor.HandleUserMessageAsync(chatId, userId, text);
    }

    public async Task ResumeMessage(string hashChatId, Guid botMessageId, string text)
    {
        var chatId = _hashId.Decode(hashChatId);
        var userId = Guid.Parse(Context.UserIdentifier!);
        await _processor.ResumeAgentLoopAsync(chatId, userId, botMessageId, text);
    }
}
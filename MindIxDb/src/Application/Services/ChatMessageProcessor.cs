using Microsoft.AspNetCore.SignalR;
using mindixdb.Infrastructure.DbContexts;

public class ChatMessageProcessor : IChatMessageProcessor
{
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;
    private readonly Guid _botUserId;
    
    public ChatMessageProcessor(AppDbContext db, IHubContext<ChatHub> hub,  IConfiguration config)
    {
        _db = db;
        _hub = hub;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
    }

    public async Task<Message> HandleUserMessageAsync(long chatId, Guid senderId, string text)
    {
        var userMessage = await SaveUserMessageAsync(chatId, senderId, text);
        await SendToClientsAsync(chatId, userMessage);

        var botMessage = await GenerateBotReplyAsync(userMessage);
        await SendToClientsAsync(chatId, botMessage);

        return userMessage;
    }

    private async Task<Message> SaveUserMessageAsync(long chatId, Guid senderId, string text)
    {
        var message = new Message
        {
            Id = Guid.NewGuid(),
            ChatId = chatId,
            SenderId = senderId,
            Question = text,
            CreatedAt = DateTime.UtcNow, 
            Status = MessageStatus.Success
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();
        return message;
    }

    private async Task<Message> GenerateBotReplyAsync(Message userMessage)
    {
        var botMessage = new Message
        {
            Id = Guid.NewGuid(),
            ChatId = userMessage.ChatId,
            SenderId = _botUserId,
            Question = null,
            CreatedAt = DateTime.UtcNow,
            Status = MessageStatus.Answering
        };

        _db.Messages.Add(botMessage);
        await _db.SaveChangesAsync(); // фиксируем начальное состояние
        await SendToClientsAsync(botMessage.ChatId, botMessage); // (опционально — показать "бот думает")

        try
        {
            // пока имитируем ответ
            var replyText = $"Принято! Вы спросили: «{userMessage.Question}»";
            botMessage.Answer = replyText;
            botMessage.Status = MessageStatus.Success;
        }
        catch (Exception ex)
        {
            botMessage.Status = MessageStatus.Failed;
            botMessage.ErrorMessage = ex.Message;
        }

        await _db.SaveChangesAsync();
        return botMessage;
    }


    private Task SendToClientsAsync(long chatId, Message message)
    {
        var dto = new
        {
            messageId = message.Id,
            chatId = message.ChatId,
            senderId = message.SenderId,
            question = message.Question,
            answer = message.Answer,
            status = message.Status.ToString(),
            error = message.ErrorMessage,
            createdAt = message.CreatedAt
        };

        return _hub.Clients.Group("chat_" + chatId).SendAsync("newMessage", dto);
    }
}
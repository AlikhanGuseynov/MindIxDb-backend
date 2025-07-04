using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class ChatMessageProcessor : IChatMessageProcessor
{
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;
    private readonly Guid _botUserId;
    private readonly AiProviderFactory _aiFactory;
    private readonly IConfiguration _config;
    public ChatMessageProcessor(
        AppDbContext db,
        IHubContext<ChatHub> hub,
        AiProviderFactory aiFactory,
        IConfiguration config)
    {
        _db = db;
        _hub = hub;
        _aiFactory = aiFactory;
        _config = config;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
    }

    public async Task<Message> HandleUserMessageAsync(long chatId, Guid senderId, string text)
    {
        var userMessage = await SaveUserMessageAsync(chatId, senderId, text);
        await SendToClientsAsync(chatId, userMessage);

        var botMessage = await GenerateBotReplyAsync(userMessage);
        await UpdateMessage(botMessage);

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
            var providerName = _config["System:Ai:Provider"] ?? "openai";
            var model = _config["System:Ai:Model"] ?? "gpt-3.5-turbo";
            var ai = _aiFactory.GetProvider(new AiProviderRequest
            {
                Provider = providerName,
                Model = model
            });
            var replyText = await ai.GenerateAnswerAsync(userMessage.Question!);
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
            id = message.Id,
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
    
    public async Task UpdateMessage(Message dto)
    {
        var message = await _db.Messages
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == dto.Id);

        if (message == null)
            return;

        await _hub.Clients
            .Group("chat_" + message.ChatId)
            .SendAsync("updateMessage", dto);
    }
    public async Task UpdateStatus(Guid messageId, string status, string? detail = null)
    {
        var chatId = await _db.Messages
            .Where(m => m.Id == messageId)
            .Select(m => m.ChatId)
            .FirstOrDefaultAsync();

        if (chatId == 0)
            return;

        var dto = new UpdateStatusDto
        {
            MessageId = messageId,
            Status = status,
            Detail = detail,
            UpdatedAt = DateTime.UtcNow
        };

        await _hub.Clients
            .Group("chat_" + chatId)
            .SendAsync("updateStatus", dto);
    }

}
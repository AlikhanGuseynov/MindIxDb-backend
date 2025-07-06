using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class ChatMessageProcessor : IChatMessageProcessor
{
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;
    private readonly Guid _botUserId;
    private readonly AiProviderFactory _aiFactory;
    private readonly IPromptBuilder _promptBuilder;
    private readonly IConfiguration _config;
    private readonly ISqlExecutor _sqlExecutor;
    public ChatMessageProcessor(
        AppDbContext db,
        IHubContext<ChatHub> hub,
        AiProviderFactory aiFactory,
        IPromptBuilder promptBuilder,
        IConfiguration config,
        ISqlExecutor sqlExecutor)
    {
        _db = db;
        _hub = hub;
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
        _config = config;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
        _sqlExecutor = sqlExecutor;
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
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var (projectId, databaseId) = await GetChatContextAsync(userMessage.ChatId);
            var intro = _promptBuilder.BuildIntro();
            var description = await _promptBuilder.BuildSchemaDescription(projectId, databaseId, userMessage.SenderId);
            var instructions = _promptBuilder.BuildInstructions(userMessage.Question);
            var prompt = $"{intro}\n\n{description}\n\n{instructions}";
            var rawReply = await ai.GenerateAnswerAsync(prompt);
            Console.OutputEncoding = Encoding.UTF8;
            Console.Write(rawReply);
            var json = JsonDocument.Parse(rawReply).RootElement;
            botMessage.AiAnswer = rawReply;

            if (json.TryGetProperty("query", out var queryProp))
            {
                botMessage.Query = queryProp.GetString();
                var result = await _sqlExecutor.ExecuteAsync(databaseId, botMessage.Query!);
                botMessage.TableData = result;
            }

            if (json.TryGetProperty("explanation", out var explanationProp))
            {
                botMessage.Explanation = explanationProp.GetString();
            }
            else if (json.TryGetProperty("answer", out var answerProp))
            {
                botMessage.Answer = answerProp.GetString();
            }
            else
            {
                botMessage.Status = MessageStatus.Failed;
                botMessage.ErrorMessage = "AI вернул неожиданный формат.";
                return botMessage;
            }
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
    
    private async Task<(long ProjectId, long DatabaseId)> GetChatContextAsync(long chatId)
    {
        var chat = await _db.Chats
                       .AsNoTracking()
                       .FirstOrDefaultAsync(c => c.Id == chatId)
                   ?? throw new Exception("Чат не найден");

        if (chat.DatabaseId == null)
            throw new Exception("У чата не указана база данных");

        return (chat.ProjectId, chat.DatabaseId.Value);
    }

}
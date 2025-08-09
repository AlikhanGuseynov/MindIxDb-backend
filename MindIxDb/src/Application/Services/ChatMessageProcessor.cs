using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Entities;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Application.DTOs; // ✅ DTO для шагов

public class ChatMessageProcessor : IChatMessageProcessor
{
    private readonly AiProviderFactory _aiFactory;
    private readonly Guid _botUserId;
    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;
    private readonly IPromptBuilder _promptBuilder;
    private readonly ISqlExecutor _sqlExecutor;
    private readonly IEnumerable<IActionHandler> _handlers;

    public ChatMessageProcessor(
        AppDbContext db,
        IHubContext<ChatHub> hub,
        AiProviderFactory aiFactory,
        IPromptBuilder promptBuilder,
        IConfiguration config,
        ISqlExecutor sqlExecutor,
        IEnumerable<IActionHandler> handlers)
    {
        _db = db;
        _hub = hub;
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
        _config = config;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
        _sqlExecutor = sqlExecutor;
        _handlers = handlers;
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
        await _db.SaveChangesAsync();
        await SendToClientsAsync(botMessage.ChatId, botMessage);

        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var (projectId, databaseId) = await GetChatContextAsync(userMessage.ChatId);

            var intro = _promptBuilder.BuildIntro();
            var schema = await _promptBuilder.BuildSchemaDescription(projectId, databaseId, userMessage.SenderId);
            var rules = "Только SELECT; всегда LIMIT; JSON строго по схеме;";
            var prompt = _promptBuilder.BuildOrchestrationPrompt(userMessage.Question!, intro, schema, rules);

            var raw = await ai.GenerateAnswerAsync(prompt);
            var doc = JsonDocument.Parse(raw);
            var stepsEl = doc.RootElement.GetProperty("steps");

            var ctx = new OrchestrationContext
            {
                ProjectId = projectId,
                DatabaseId = databaseId,
                UserId = userMessage.SenderId
            };

            var steps = stepsEl.EnumerateArray()
                .Select(e => new Step(
                    e.GetProperty("id").GetString()!,
                    e.GetProperty("type").GetString()!,
                    e.GetProperty("args")
                ))
                .ToList();

            foreach (var step in steps)
            {
                await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} started");

                var handler = _handlers.FirstOrDefault(h => 
                        string.Equals(h.Type, step.Type, StringComparison.OrdinalIgnoreCase))
                    ?? throw new Exception($"No handler for type {step.Type}");

                var started = DateTime.UtcNow;
                var persisted = await PersistStepStartAsync(botMessage.Id, step, started);

                try
                {
                    var result = await handler.HandleAsync(step, ctx, CancellationToken.None);
                    ctx.Results[step.Id] = result;

                    await PersistStepFinishAsync(persisted, "Success", result, null);

                    // отправляем DTO вместо EF сущности
                    await _hub.Clients.Group("chat_" + botMessage.ChatId)
                        .SendAsync("stepCompleted", new MessageResDto
                        {
                            Id = persisted.Id,
                            SenderId = botMessage.SenderId,
                            Question = botMessage.Question ?? string.Empty,
                            Answer = botMessage.Answer,
                            AiAnswer = botMessage.AiAnswer,
                            Query = botMessage.Query,
                            Explanation = botMessage.Explanation,
                            TableData = botMessage.TableData,
                            CreatedAt = botMessage.CreatedAt,
                            Status = botMessage.Status,
                            ErrorMessage = botMessage.ErrorMessage
                        });

                    if (step.Type == "ExecuteSql")
                    {
                        await _hub.Clients.Group("chat_" + botMessage.ChatId).SendAsync("tablePreview", new
                        {
                            messageId = botMessage.Id,
                            stepId = step.Id,
                            result = result.Data
                        });
                    }
                }
                catch (Exception ex)
                {
                    await PersistStepFinishAsync(persisted, "Failed", null, ex.Message);
                    throw;
                }
            }

            botMessage.AiAnswer = raw;
            botMessage.Answer = ctx.Results.Values
                .FirstOrDefault(r => r.Type == "Summarize")?.Text ?? "Готово.";

            var exec = ctx.Results.Values.FirstOrDefault(r => r.Type == "ExecuteSql");
            if (exec?.Data is not null)
                botMessage.TableData = JsonSerializer.Serialize(exec.Data);

            botMessage.Status = MessageStatus.Success;
        }
        catch (Exception ex)
        {
            botMessage.Status = MessageStatus.Failed;
            botMessage.ErrorMessage = ex.Message;
        }

        await _db.SaveChangesAsync();
        await UpdateMessage(botMessage);
        return botMessage;
    }

    private async Task<MessageStep> PersistStepStartAsync(Guid messageId, Step step, DateTime startedAt)
    {
        var ms = new MessageStep
        {
            Id = Guid.NewGuid(),
            MessageId = messageId,
            StepId = step.Id,
            Type = step.Type,
            ArgsJson = step.Args.GetRawText(),
            Status = "Running",
            StartedAt = startedAt
        };

        _db.MessageSteps.Add(ms);
        await _db.SaveChangesAsync();

        await _hub.Clients.Group("chat_" + await GetChatIdByMessageId(messageId))
            .SendAsync("stepStarted", ms.ToDto());

        return ms;
    }

    private async Task PersistStepFinishAsync(MessageStep ms, string status, StepResult? result, string? error)
    {
        ms.Status = status;
        ms.FinishedAt = DateTime.UtcNow;
        ms.OutputJson = result is null ? null : JsonSerializer.Serialize(result);
        ms.Error = error;

        _db.MessageSteps.Update(ms);
        await _db.SaveChangesAsync();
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
        var chatId = await _db.Messages
            .Where(m => m.Id == dto.Id)
            .Select(m => m.ChatId)
            .FirstOrDefaultAsync();

        if (chatId == 0) return;

        var res = new MessageResDto
        {
            Id = dto.Id,
            SenderId = dto.SenderId,
            Question = dto.Question ?? string.Empty,
            Answer = dto.Answer,
            AiAnswer = dto.AiAnswer,
            Query = dto.Query,
            Explanation = dto.Explanation,
            TableData = dto.TableData,
            CreatedAt = dto.CreatedAt,
            Status = dto.Status,
            ErrorMessage = dto.ErrorMessage
        };

        await _hub.Clients.Group("chat_" + chatId).SendAsync("updateMessage", res); // ✅ плоский DTO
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

        await _hub.Clients.Group("chat_" + chatId)
            .SendAsync("updateStatus", dto);
    }

    private async Task<long> GetChatIdByMessageId(Guid messageId)
    {
        return await _db.Messages
            .Where(m => m.Id == messageId)
            .Select(m => m.ChatId)
            .FirstAsync();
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

using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Entities;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Application.DTOs;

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

        // ВАЖНО: возвращаем botMessage, чтобы клиент знал messageId контейнера ответа
        return botMessage;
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
            botMessage.AiAnswer = raw;

            var doc = JsonDocument.Parse(raw);
            var stepsEl = doc.RootElement.GetProperty("steps");

            var ctx = new OrchestrationContext
            {
                ProjectId = projectId,
                DatabaseId = databaseId,
                UserId = userMessage.SenderId
                // Убедись, что внутри OrchestrationContext Results инициализирован (new Dictionary<...>())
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

                // ВАЖНО: передаем chatId напрямую, не ходим в БД за ним по messageId
                var persisted = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                try
                {
                    var result = await handler.HandleAsync(step, ctx, CancellationToken.None);
                    ctx.Results[step.Id] = result;

                    await PersistStepFinishAsync(persisted, "Success", result, null);

                    // 1) Отправка блока ответа (Text/Table/Chart) в UI
                    await EmitResultAsMessagePartAsync(botMessage, step, result, userMessage.Question);

                    // 2) Опциональный прогресс-сигнал
                    await _hub.Clients.Group("chat_" + botMessage.ChatId)
                        .SendAsync("stepCompleted", new
                        {
                            messageId = botMessage.Id,
                            stepId = step.Id,
                            type = step.Type,
                            status = "Success"
                        });
                }
                catch (Exception ex)
                {
                    await PersistStepFinishAsync(persisted, "Failed", null, ex.Message);

                    // Ошибку тоже показываем как отдельный Part
                    await AddAndEmitPartAsync(
                        botMessage.ChatId,
                        botMessage.Id,
                        type: "Error",
                        payloadJson: JsonSerializer.Serialize(new { stepId = step.Id, message = ex.Message })
                    );

                    throw;
                }
            }

            botMessage.Status = MessageStatus.Success;

            botMessage.Answer =
                ctx.Results.Values.LastOrDefault(r => string.Equals(r.Type, "Summarize", StringComparison.OrdinalIgnoreCase))?.Text
                ?? ctx.Results.Values.LastOrDefault(r => !string.IsNullOrWhiteSpace(r.Text))?.Text
                ?? "Готово.";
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

    /// <summary>
    /// Превращает StepResult в MessagePart и пушит в UI.
    /// </summary>
    private async Task EmitResultAsMessagePartAsync(Message botMessage, Step step, StepResult result, string? userQuestion)
    {
        // 1) ExecuteSql -> Table
        if (string.Equals(result.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
        {
            // ExecuteSqlHandler возвращает Data как string (JSON): { columns, rows, rowCount, truncated }
            if (result.Data is string tableJson)
            {
                var title = BuildTableTitle(userQuestion, step.Id);
                var payloadJson = BuildTablePayloadJson(step.Id, title, tableJson);

                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Table", payloadJson);
                return;
            }

            // fallback если Data не строка
            var fallbackPayload = JsonSerializer.Serialize(new
            {
                stepId = step.Id,
                title = BuildTableTitle(userQuestion, step.Id),
                table = result.Data
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Table", fallbackPayload);
            return;
        }

        // 2) Любой текстовый результат -> Text
        if (!string.IsNullOrWhiteSpace(result.Text))
        {
            var payloadJson = JsonSerializer.Serialize(new
            {
                stepId = step.Id,
                text = result.Text
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text", payloadJson);
            return;
        }

        // 3) Заглушка под графики
        if (string.Equals(result.Type, "BuildChart", StringComparison.OrdinalIgnoreCase))
        {
            var payloadJson = JsonSerializer.Serialize(new
            {
                stepId = step.Id,
                chart = result.Data
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Chart", payloadJson);
            return;
        }

        // 4) Пусто -> ничего не отправляем
    }

    private static string BuildTableTitle(string? userQuestion, string stepId)
    {
        return $"Result ({stepId})";
    }

    /// <summary>
    /// Встраивает tableJson как RAW JSON, без двойной сериализации.
    /// payload: { stepId, title, table: <RAW JSON> }
    /// </summary>
    private static string BuildTablePayloadJson(string stepId, string title, string tableJson)
    {
        using var tableDoc = JsonDocument.Parse(tableJson);

        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("stepId", stepId);
            w.WriteString("title", title);

            w.WritePropertyName("table");
            tableDoc.RootElement.WriteTo(w);

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private async Task AddAndEmitPartAsync(long chatId, Guid messageId, string type, string payloadJson)
    {
        var order = await GetNextPartOrderAsync(messageId);

        var part = new MessagePart
        {
            Id = Guid.NewGuid(),
            MessageId = messageId,
            Order = order,
            Type = type,
            PayloadJson = payloadJson,
            CreatedAt = DateTime.UtcNow
        };

        _db.MessageParts.Add(part);
        await _db.SaveChangesAsync();

        var dto = new MessagePartResDto
        {
            Id = part.Id,
            MessageId = part.MessageId,
            Order = part.Order,
            Type = part.Type,
            PayloadJson = part.PayloadJson,
            CreatedAt = part.CreatedAt
        };

        await _hub.Clients.Group("chat_" + chatId)
            .SendAsync("messagePartAdded", dto);
    }

    private async Task<int> GetNextPartOrderAsync(Guid messageId)
    {
        var last = await _db.MessageParts
            .Where(p => p.MessageId == messageId)
            .MaxAsync(p => (int?)p.Order);

        return (last ?? 0) + 1;
    }

    private async Task<MessageStep> PersistStepStartAsync(long chatId, Guid messageId, Step step, DateTime startedAt)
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

        await _hub.Clients.Group("chat_" + chatId)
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
        var msg = await _db.Messages
            .AsNoTracking()
            .Include(m => m.Parts)
            .FirstOrDefaultAsync(m => m.Id == dto.Id);

        if (msg is null) return;

        var chatId = msg.ChatId;
        if (chatId == 0) return;

        var res = new MessageResDto
        {
            Id = msg.Id,
            SenderId = msg.SenderId,
            Question = msg.Question ?? string.Empty,
            Answer = msg.Answer,
            AiAnswer = msg.AiAnswer,
            Query = msg.Query,
            Explanation = msg.Explanation,
            TableData = null,
            CreatedAt = msg.CreatedAt,
            Status = msg.Status,
            ErrorMessage = msg.ErrorMessage,
            Parts = msg.Parts
                .OrderBy(p => p.Order)
                .Select(p => new MessagePartResDto
                {
                    Id = p.Id,
                    MessageId = p.MessageId,
                    Order = p.Order,
                    Type = p.Type,
                    PayloadJson = p.PayloadJson,
                    CreatedAt = p.CreatedAt
                })
                .ToList()
        };

        await _hub.Clients.Group("chat_" + chatId)
            .SendAsync("updateMessage", res);
    }

    public async Task UpdateStatus(Guid messageId, string status, string? detail = null)
    {
        var chatId = await _db.Messages
            .Where(m => m.Id == messageId)
            .Select(m => m.ChatId)
            .FirstOrDefaultAsync();

        if (chatId == 0) return;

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

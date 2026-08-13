using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Application.DTOs;
using MindixDb.Domain.Entities;
using MindIxDb.Application.Agent;
using MindIxDb.Application.Agent.Tools;
using MindIxDb.Application.Interfaces;
using MindIxDb.Infrastructure.Observability;

/// <summary>
/// Приём сообщения пользователя и запуск хода агента.
///
/// От прежней версии остались только границы: сохранение сообщений, события
/// newMessage / updateMessage / updateStatus и разрешение контекста чата.
/// Вся оркестрация ушла в TurnRunner — плана больше нет, модель решает
/// следующий шаг сама, глядя на историю.
/// </summary>
public class ChatMessageProcessor : IChatMessageProcessor
{
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub> _hub;
    private readonly IConfiguration _config;
    private readonly Guid _botUserId;
    private readonly LangfuseTracing _tracing;
    private readonly AgentRuntimeOptions _agentRuntimeOptions;
    private readonly TurnRunner _turnRunner;
    private readonly IThreadStore _threadStore;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ChatMessageProcessor> _logger;

    public ChatMessageProcessor(
        AppDbContext db,
        IHubContext<ChatHub> hub,
        IConfiguration config,
        LangfuseTracing tracing,
        IOptions<AgentRuntimeOptions> agentRuntimeOptions,
        TurnRunner turnRunner,
        IThreadStore threadStore,
        IServiceScopeFactory scopeFactory,
        ILogger<ChatMessageProcessor> logger)
    {
        _db = db;
        _hub = hub;
        _config = config;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
        _tracing = tracing;
        _agentRuntimeOptions = agentRuntimeOptions.Value;
        _turnRunner = turnRunner;
        _threadStore = threadStore;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task<Message> HandleUserMessageAsync(long chatId, Guid senderId, string text)
    {
        var userMessage = await SaveUserMessageAsync(chatId, senderId, text);

        // Считаем до запуска фона: в фоновой задаче свой DbContext увидит уже и
        // сообщение бота, и «первое» стало бы неотличимо от второго.
        var isFirstMessage = await _db.Messages.CountAsync(message => message.ChatId == chatId) == 1;

        try
        {
            using var activity = _tracing.StartRootSessionActivity(
                chatId.ToString(),
                chatId,
                senderId,
                userMessage.Id);

            await SendToClientsAsync(chatId, userMessage);

            if (isFirstMessage)
                StartTitleGeneration(chatId, text);

            var botMessage = await GenerateBotReplyAsync(userMessage);
            await UpdateMessage(botMessage);

            // Возвращаем botMessage, чтобы клиент знал messageId контейнера ответа.
            return botMessage;
        }
        finally
        {
            // Иначе Activity.Current утечёт в следующий вызов хаба.
            LangfuseTracing.ClearActivityContext();
        }
    }

    /// <summary>
    /// Название чата генерируется в фоне.
    ///
    /// Ждать его нельзя: это лишний вызов модели перед ответом агента ради строки
    /// в сайдбаре. Своя область видимости обязательна — AppDbContext зарегистрирован
    /// как scoped и здесь же занят ходом агента, а он не потокобезопасен.
    /// </summary>
    private void StartTitleGeneration(long chatId, string question)
    {
        _ = Task.Run(async () =>
        {
            // Ход агента живёт в своём трейсе; унаследованный контекст подвесил бы
            // эту генерацию под уже закрытый span.
            LangfuseTracing.ClearActivityContext();

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var titleService = scope.ServiceProvider.GetRequiredService<IChatTitleService>();
                await titleService.GenerateForFirstMessageAsync(chatId, question);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Фоновая генерация названия чата {ChatId} сорвалась", chatId);
            }
        });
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
            var (projectId, databaseId, databaseType) = await GetChatContextAsync(userMessage.ChatId);
            await AddChatContextTagsAsync(projectId, databaseId);

            await RunHistoryTurnAsync(userMessage, botMessage, projectId, databaseId, databaseType);
        }
        catch (Exception ex)
        {
            botMessage.Status = MessageStatus.Failed;
            botMessage.ErrorMessage = ex.Message;
        }

        await _db.SaveChangesAsync();

        return botMessage;
    }

    /// <summary>
    /// Один ход агента.
    ///
    /// Message.Answer и Status выставляет сам приёмник событий по TurnCompleted /
    /// TurnFailed — сущность отслеживается тем же DbContext, поэтому botMessage
    /// здесь уже актуален.
    /// </summary>
    private async Task RunHistoryTurnAsync(
        Message userMessage,
        Message botMessage,
        long projectId,
        long databaseId,
        string databaseType)
    {
        var history = await _threadStore.LoadAsync(botMessage.ChatId);

        var context = new AgentTurnContext
        {
            ChatId = botMessage.ChatId,
            MessageId = botMessage.Id,
            ProjectId = projectId,
            DatabaseId = databaseId,
            UserId = userMessage.SenderId,
            DatabaseType = databaseType,
            DefaultRowLimit = _config.GetValue("Chat:DefaultRowLimit", 200),
            ModelVisibleRowLimit = _agentRuntimeOptions.ModelVisibleRowLimit,
            MaxIterations = _agentRuntimeOptions.ResolveCurrentMode().MaxIterations
        };

        await _turnRunner.RunAsync(userMessage.Question ?? string.Empty, history, context);

        // Сохраняем историю в любом случае: даже прерванный ход содержит выполненные
        // запросы, и терять их — значит заставить агента повторить работу.
        await _threadStore.SaveAsync(botMessage.ChatId, botMessage.Id, history);
    }

    private async Task AddChatContextTagsAsync(long projectId, long databaseId)
    {
        var activity = Activity.Current;
        if (activity is null)
            return;

        activity.SetTag("project.id", projectId);
        activity.SetTag("db.id", databaseId);

        var databaseType = await _db.Databases
            .AsNoTracking()
            .Where(database => database.Id == databaseId)
            .Select(database => (DatabaseType?)database.Type)
            .FirstOrDefaultAsync();

        if (databaseType.HasValue)
            activity.SetTag("db.type", databaseType.Value.ToString());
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
            .Include(item => item.Steps)
            .Include(item => item.Parts)
            .FirstOrDefaultAsync(item => item.Id == dto.Id);

        if (message is null || message.ChatId == 0)
            return;

        var response = new MessageResDto
        {
            Id = message.Id,
            SenderId = message.SenderId,
            Question = message.Question ?? string.Empty,
            Answer = message.Answer,
            AiAnswer = message.AiAnswer,
            Query = message.Query,
            Explanation = message.Explanation,
            TableData = null,
            CreatedAt = message.CreatedAt,
            Status = message.Status,
            ErrorMessage = message.ErrorMessage,
            Steps = message.Steps
                .OrderBy(step => step.StartedAt)
                .ThenBy(step => step.Id)
                .Select((step, index) => step.ToChatStepDto(index + 1))
                .OrderBy(step => step.Order)
                .ToList(),
            Parts = message.Parts
                .OrderBy(part => part.Order)
                .Select(part => new MessagePartResDto
                {
                    Id = part.Id,
                    MessageId = part.MessageId,
                    Order = part.Order,
                    Type = part.Type,
                    PayloadJson = ParseJsonElement(part.PayloadJson),
                    CreatedAt = part.CreatedAt,
                    MetadataJson = MessagePartMetadata.Extract(part.PayloadJson)
                })
                .ToList()
        };

        await _hub.Clients.Group("chat_" + message.ChatId).SendAsync("updateMessage", response);
    }

    public async Task UpdateStatus(Guid messageId, string status, string? detail = null)
    {
        var chatId = await _db.Messages
            .Where(message => message.Id == messageId)
            .Select(message => message.ChatId)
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

        await _hub.Clients.Group("chat_" + chatId).SendAsync("updateStatus", dto);
    }

    private async Task<(long ProjectId, long DatabaseId, string DatabaseType)> GetChatContextAsync(long chatId)
    {
        var chat = await _db.Chats
                       .AsNoTracking()
                       .FirstOrDefaultAsync(item => item.Id == chatId)
                   ?? throw new Exception("Чат не найден");

        if (chat.DatabaseId is null)
            throw new Exception("У чата не указана база данных");

        // Тип СУБД нужен системному промпту: без него модель пишет SQL без учёта
        // диалекта и получает отказ уже от базы.
        var databaseType = await _db.Databases
            .AsNoTracking()
            .Where(database => database.Id == chat.DatabaseId.Value)
            .Select(database => database.Type)
            .FirstOrDefaultAsync();

        return (chat.ProjectId, chat.DatabaseId.Value, databaseType.ToString());
    }

    private static JsonElement ParseJsonElement(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

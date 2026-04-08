using System.Text.Json;
using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MindixDb.Application.DTOs;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Entities;
using MindIxDb.Infrastructure.Observability;
using mindixdb.Infrastructure.DbContexts;
using Microsoft.Extensions.Options;

public class ChatMessageProcessor : IChatMessageProcessor
{
    private const int TablePreviewLimit = 30;

    private readonly IAiProviderFactory _aiFactory;
    private readonly IChatSummaryService _chatSummaryService;
    private readonly Guid _botUserId;
    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly IEnumerable<IActionHandler> _handlers;
    private readonly IHubContext<ChatHub> _hub;
    private readonly IPromptBuilder _promptBuilder;
    private readonly ISqlExecutor _sqlExecutor;
    private readonly LangfuseTracing _tracing;
    private readonly IAgentOrchestrator _agentOrchestrator;
    private readonly AgentRuntimeOptions _agentRuntimeOptions;

    public ChatMessageProcessor(
        AppDbContext db,
        IHubContext<ChatHub> hub,
        IAiProviderFactory aiFactory,
        IPromptBuilder promptBuilder,
        IConfiguration config,
        ISqlExecutor sqlExecutor,
        IChatSummaryService chatSummaryService,
        IEnumerable<IActionHandler> handlers,
        LangfuseTracing tracing,
        IAgentOrchestrator agentOrchestrator,
        IOptions<AgentRuntimeOptions> agentRuntimeOptions)
    {
        _db = db;
        _hub = hub;
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
        _config = config;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
        _sqlExecutor = sqlExecutor;
        _chatSummaryService = chatSummaryService;
        _handlers = handlers;
        _tracing = tracing;
        _agentOrchestrator = agentOrchestrator;
        _agentRuntimeOptions = agentRuntimeOptions.Value;
    }

    public async Task<Message> HandleUserMessageAsync(long chatId, Guid senderId, string text)
    {
        var userMessage = await SaveUserMessageAsync(chatId, senderId, text);
        try
        {
            using var activity = _tracing.StartRootSessionActivity(
                chatId.ToString(),
                chatId,
                senderId,
                userMessage.Id);
            await SendToClientsAsync(chatId, userMessage);

            var botMessage = await GenerateBotReplyAsync(userMessage);
            await UpdateMessage(botMessage);

            // возвращаем botMessage, чтобы клиент знал messageId контейнера ответа
            return botMessage;
        }
        finally
        {
            // Prevent Activity.Current from leaking to subsequent SignalR hub invocations.
            // Without this, the next user message would inherit the current activity context.
            LangfuseTracing.ClearActivityContext();
        }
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
            var (projectId, databaseId) = await GetChatContextAsync(userMessage.ChatId);
            await AddChatContextTagsAsync(projectId, databaseId);

            if (_agentRuntimeOptions.UseAgent)
            {
                await GenerateAgentReplyAsync(userMessage, botMessage, projectId, databaseId);
                await _db.SaveChangesAsync();
                await UpdateMessage(botMessage);
                return botMessage;
            }

            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);

            var intro = _promptBuilder.BuildIntro();
            var schema = await _promptBuilder.BuildSchemaDescription(projectId, databaseId, userMessage.SenderId);
            var rules = "Только SELECT; всегда LIMIT; JSON строго по схеме;";
            var summaryWindow = _config.GetValue("Chat:SummaryRecentWindow", 12);
            var chatSummary =
                await _chatSummaryService.EnsureUpToDateAsync(userMessage.ChatId, summaryWindow, CancellationToken.None);
            var prompt = _promptBuilder.BuildOrchestrationPrompt(
                userMessage.Question!,
                intro,
                schema,
                rules,
                chatSummary
            );

            var raw = await ai.GenerateAnswerAsync(prompt);
            botMessage.AiAnswer = raw;

            using var doc = JsonDocument.Parse(raw);

            if (!doc.RootElement.TryGetProperty("steps", out var stepsEl) ||
                stepsEl.ValueKind != JsonValueKind.Array)
            {
                throw new Exception("AI orchestration JSON missing 'steps' array.");
            }

            var ctx = new OrchestrationContext
            {
                ProjectId = projectId,
                DatabaseId = databaseId,
                UserId = userMessage.SenderId
            };

            var steps = stepsEl.EnumerateArray()
                .Select((e, index) => new Step(
                    e.GetProperty("id").GetString()!,
                    e.GetProperty("type").GetString()!,
                    e.GetProperty("args"),
                    index + 1,
                    e.TryGetProperty("title", out var titleEl) ? titleEl.GetString() : BuildLegacyStepTitle(e, index + 1),
                    e.TryGetProperty("description", out var descriptionEl) ? descriptionEl.GetString() : BuildLegacyStepDescription(e)
                ))
                .ToList();

            await SyncPlannedStepsAsync(botMessage.ChatId, botMessage.Id, steps);

            foreach (var step in steps)
            {
                await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} started");

                // ✅ КЛЮЧЕВОЙ ФИКС:
                // Step "Answer" — это готовый текст, его нельзя генерировать повторно через LLM.
                // Просто берём текст из args и пушим как Text-part.
                if (string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase))
                {
                    var persisted = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                    var answerText = ExtractAnswerText(step.Args);

                    var result = new StepResult(
                        StepId: step.Id,
                        Type: "Answer",
                        Text: answerText,
                        Data: null
                    );

                    ctx.Results[step.Id] = result;

                    await PersistStepFinishAsync(persisted, "Success", result, null);

                    await EmitResultAsMessagePartAsync(
                        botMessage,
                        step,
                        result,
                        userMessage.Question,
                        projectId,
                        databaseId
                    );

                    continue;
                }

                var handler = _handlers.FirstOrDefault(h =>
                                  string.Equals(h.Type, step.Type, StringComparison.OrdinalIgnoreCase))
                              ?? throw new Exception($"No handler for type {step.Type}");

                var persistedStep = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                try
                {
                    var result = await handler.HandleAsync(step, ctx, CancellationToken.None);
                    ctx.Results[step.Id] = result;

                    await PersistStepFinishAsync(persistedStep, "Success", result, null);

                    // Отправка блока ответа (Text/Table/Chart) в UI
                    await EmitResultAsMessagePartAsync(
                        botMessage,
                        step,
                        result,
                        userMessage.Question,
                        projectId,
                        databaseId
                    );

                }
                catch (Exception ex)
                {
                    await PersistStepFinishAsync(persistedStep, "Failed", null, ex.Message);

                    await AddAndEmitPartAsync(
                        botMessage.ChatId,
                        botMessage.Id,
                        "Error",
                        JsonSerializer.Serialize(new { stepId = step.Id, message = ex.Message })
                    );

                    throw;
                }
            }

            botMessage.Status = MessageStatus.Success;

            // Итоговый answer: сначала Summarize, иначе последний непустой Text.
            // (Если в плане был Answer-step — он попадёт сюда как последняя Text-часть и станет answer.)
            botMessage.Answer =
                ctx.Results.Values
                    .LastOrDefault(r => string.Equals(r.Type, "Summarize", StringComparison.OrdinalIgnoreCase))?.Text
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

    private async Task GenerateAgentReplyAsync(Message userMessage, Message botMessage, long projectId, long databaseId)
    {
        var context = new AgentExecutionContext
        {
            ChatId = botMessage.ChatId,
            MessageId = botMessage.Id,
            ProjectId = projectId,
            DatabaseId = databaseId,
            UserId = userMessage.SenderId,
            UserInput = userMessage.Question ?? string.Empty,
            DefaultRowLimit = _config.GetValue("Chat:DefaultRowLimit", 200)
        };

        var outcome = await _agentOrchestrator.RunAsync(context, CancellationToken.None);
        botMessage.AiAnswer = context.PlanHistory.Count == 0 ? null : JsonSerializer.Serialize(context.PlanHistory);
        botMessage.Answer = outcome.FinalAnswer;
        botMessage.Status = outcome.Success ? MessageStatus.Success : MessageStatus.Failed;
        botMessage.ErrorMessage = outcome.ErrorMessage;
    }

    private static string ExtractAnswerText(JsonElement args)
    {
        // Поддержка обоих вариантов:
        // - правильный: args.text
        // - текущий у тебя: args.question
        if (args.ValueKind != JsonValueKind.Object)
            return string.Empty;

        if (args.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
            return textEl.GetString() ?? string.Empty;

        if (args.TryGetProperty("question", out var qEl) && qEl.ValueKind == JsonValueKind.String)
            return qEl.GetString() ?? string.Empty;

        return string.Empty;
    }

    private async Task AddChatContextTagsAsync(long projectId, long databaseId)
    {
        var activity = Activity.Current;
        if (activity == null) return;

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

    /// <summary>
    /// Превращает StepResult в MessagePart и пушит в UI.
    /// Формат Table payload: { stepId, title, columns, tableRef { resultId, preview, previewLimit, rowCount, truncated } }
    /// </summary>
    private async Task EmitResultAsMessagePartAsync(
        Message botMessage,
        Step step,
        StepResult result,
        string? userQuestion,
        long projectId,
        long databaseId)
    {
        // 1) ExecuteSql -> Table (tableRef + preview)
        if (string.Equals(result.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
        {
            if (result.Data is string tableJson)
            {
                var title = BuildTableTitle(userQuestion, step.Id);

                var payloadJson = await BuildAndPersistTableRefPayloadAsync(
                    botMessage,
                    step,
                    title,
                    tableJson,
                    projectId,
                    databaseId,
                    TablePreviewLimit
                );

                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Table", payloadJson);
                return;
            }

            // fallback если Data не строка
            var fallbackPayload = JsonSerializer.Serialize(new
            {
                stepId = step.Id,
                title = BuildTableTitle(userQuestion, step.Id),
                tableRef = new
                {
                    resultId = (Guid?)null,
                    preview = Array.Empty<object[]>(),
                    previewLimit = TablePreviewLimit,
                    rowCount = 0,
                    truncated = true
                },
                columns = Array.Empty<object>(),
                raw = result.Data
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Table", fallbackPayload);
            return;
        }

        // 2) BuildChart -> Chart (spec object)
        if (string.Equals(result.Type, "BuildChart", StringComparison.OrdinalIgnoreCase))
        {
            if (result.Data is null)
                throw new Exception("BuildChart result data is required");
            if (result.Data is string)
                throw new Exception("BuildChart result data must be an object, not a JSON string");

            var payloadJson = JsonSerializer.Serialize(new
            {
                stepId = step.Id,
                title = BuildChartTitle(userQuestion, step.Id),
                spec = result.Data
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Chart", payloadJson);

            if (!string.IsNullOrWhiteSpace(result.Text))
            {
                var textPayload = JsonSerializer.Serialize(new
                {
                    stepId = step.Id,
                    text = result.Text
                });

                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text", textPayload);
            }

            return;
        }

        // 3) Любой текстовый результат (включая Answer)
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

        // 4) Пусто -> ничего не отправляем
    }

    private static string BuildTableTitle(string? userQuestion, string stepId) => $"Result ({stepId})";
    private static string BuildChartTitle(string? userQuestion, string stepId) => $"Chart ({stepId})";

    /// <summary>
    /// 1) Парсит tableJson: { columns, rows, rowCount, truncated }
    /// 2) Создаёт preview (первые N строк)
    /// 3) Сохраняет TableResult (для resultId)
    /// 4) Возвращает payloadJson для MessagePart типа Table:
    /// { stepId, title, columns, tableRef { resultId, preview, previewLimit, rowCount, truncated } }
    /// </summary>
    private async Task<string> BuildAndPersistTableRefPayloadAsync(
        Message botMessage,
        Step step,
        string title,
        string tableJson,
        long projectId,
        long databaseId,
        int previewLimit)
    {
        using var tableDoc = JsonDocument.Parse(tableJson);
        var root = tableDoc.RootElement;

        if (!root.TryGetProperty("columns", out var columnsEl))
            throw new Exception("ExecuteSql result missing 'columns'");

        if (!root.TryGetProperty("rows", out var rowsEl))
            throw new Exception("ExecuteSql result missing 'rows'");

        var rowCount =
            root.TryGetProperty("rowCount", out var rcEl) && rcEl.ValueKind == JsonValueKind.Number
                ? rcEl.GetInt32()
                : rowsEl.ValueKind == JsonValueKind.Array
                    ? rowsEl.GetArrayLength()
                    : 0;

        // ✅ Упростил и сделал безопасно
        var truncated = root.TryGetProperty("truncated", out var trEl) && trEl.ValueKind == JsonValueKind.True;

        // preview: List<object?[]>
        var preview = new List<object?[]>(previewLimit);

        if (rowsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rowsEl.EnumerateArray().Take(previewLimit))
            {
                var arr = JsonSerializer.Deserialize<object?[]>(row.GetRawText()) ?? Array.Empty<object?>();
                preview.Add(arr);
            }
        }

        var tableResult = new TableResult
        {
            Id = Guid.NewGuid(),
            MessageId = botMessage.Id,
            ChatId = botMessage.ChatId,
            ProjectId = projectId,
            DatabaseId = databaseId,
            StepId = step.Id,
            ColumnsJson = columnsEl.GetRawText(),
            RowsJson = rowsEl.GetRawText(),
            RowCount = rowCount,
            Truncated = truncated,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        };

        _db.Set<TableResult>().Add(tableResult);
        await _db.SaveChangesAsync();

        var payload = new
        {
            stepId = step.Id,
            title,
            columns = JsonSerializer.Deserialize<object>(columnsEl.GetRawText()),
            tableRef = new
            {
                resultId = tableResult.Id,
                preview,
                previewLimit,
                rowCount,
                truncated
            }
        };

        return JsonSerializer.Serialize(payload);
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
            PayloadJson = ParseJsonElement(part.PayloadJson),
            CreatedAt = part.CreatedAt,
            MetadataJson = ExtractPartMetadata(part.PayloadJson)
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
        var ms = await _db.MessageSteps
            .FirstOrDefaultAsync(x => x.MessageId == messageId && x.StepId == step.Id)
            ?? new MessageStep
            {
                Id = Guid.NewGuid(),
                MessageId = messageId,
                StepId = step.Id
            };

        ms.Type = step.Type;
        ms.ArgsJson = ChatMessageStepExtensions.BuildArgsJsonWithMetadata(
            step.Args,
            step.Order,
            step.Title ?? BuildLegacyStepTitle(step.Type, step.Order),
            step.Description);
        ms.Status = "Running";
        ms.StartedAt = startedAt;
        ms.FinishedAt = null;
        ms.Error = null;

        if (_db.Entry(ms).State == EntityState.Detached)
            _db.MessageSteps.Add(ms);

        await _db.SaveChangesAsync();

        await _hub.Clients.Group("chat_" + chatId)
            .SendAsync("stepStarted", ms.ToDto());
        await _hub.Clients.Group("chat_" + chatId)
            .SendAsync("stepUpdated", ms.ToChatStepUpdateDto(messageId, step.Order));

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

        var stepUpdate = ms.ToChatStepUpdateDto(ms.MessageId);
        var chatId = await _db.Messages
            .Where(m => m.Id == ms.MessageId)
            .Select(m => m.ChatId)
            .FirstAsync();

        await _hub.Clients.Group("chat_" + chatId)
            .SendAsync("stepCompleted", stepUpdate);
        await _hub.Clients.Group("chat_" + chatId)
            .SendAsync("stepUpdated", stepUpdate);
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
            .Include(m => m.Steps)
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
            Steps = msg.Steps
                .Where(s => !string.Equals(s.Type, "Plan", StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.StartedAt)
                .ThenBy(s => s.Id)
                .Select((s, index) => s.ToChatStepDto(index + 1))
                .OrderBy(s => s.Order)
                .ToList(),
            Parts = msg.Parts
                .OrderBy(p => p.Order)
                .Select(p => new MessagePartResDto
                {
                    Id = p.Id,
                    MessageId = p.MessageId,
                    Order = p.Order,
                    Type = p.Type,
                    PayloadJson = ParseJsonElement(p.PayloadJson),
                    CreatedAt = p.CreatedAt,
                    MetadataJson = ExtractPartMetadata(p.PayloadJson)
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

    private static JsonElement ParseJsonElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static JsonElement? ExtractPartMetadata(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var metadata = new Dictionary<string, object?>();
            if (root.TryGetProperty("stepId", out var stepIdEl))
                metadata["stepId"] = stepIdEl.GetString();
            if (root.TryGetProperty("title", out var titleEl))
                metadata["title"] = titleEl.GetString();
            if (metadata.Count == 0)
                return null;

            using var metadataDoc = JsonDocument.Parse(JsonSerializer.Serialize(metadata));
            return metadataDoc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    private async Task SyncPlannedStepsAsync(long chatId, Guid messageId, IReadOnlyList<Step> steps)
    {
        var existingSteps = await _db.MessageSteps
            .Where(x => x.MessageId == messageId)
            .ToDictionaryAsync(x => x.StepId);

        foreach (var step in steps)
        {
            if (!existingSteps.TryGetValue(step.Id, out var persisted))
            {
                persisted = new MessageStep
                {
                    Id = Guid.NewGuid(),
                    MessageId = messageId,
                    StepId = step.Id,
                    StartedAt = DateTime.UtcNow
                };
                _db.MessageSteps.Add(persisted);
            }

            persisted.Type = step.Type;
            persisted.ArgsJson = ChatMessageStepExtensions.BuildArgsJsonWithMetadata(
                step.Args,
                step.Order,
                step.Title ?? BuildLegacyStepTitle(step.Type, step.Order),
                step.Description);
            persisted.Status = "Pending";
            persisted.FinishedAt = null;
            persisted.Error = null;
        }

        await _db.SaveChangesAsync();

        foreach (var step in await _db.MessageSteps
                     .Where(x => x.MessageId == messageId)
                     .OrderBy(x => x.StartedAt)
                     .ThenBy(x => x.Id)
                     .ToListAsync())
        {
            await _hub.Clients.Group("chat_" + chatId)
                .SendAsync("stepUpdated", step.ToChatStepUpdateDto(messageId));
        }
    }

    private static string BuildLegacyStepTitle(JsonElement stepElement, int order)
    {
        var type = stepElement.GetProperty("type").GetString() ?? "Step";
        return BuildLegacyStepTitle(type, order);
    }

    private static string BuildLegacyStepTitle(string type, int order)
    {
        return type switch
        {
            "ExecuteSql" => $"Получение данных #{order}",
            "BuildChart" => $"Построение графика #{order}",
            "Explain" => $"Пояснение результата #{order}",
            "Summarize" => "Подготовка итогового вывода",
            "Answer" => "Формирование ответа",
            _ => $"{type} #{order}"
        };
    }

    private static string? BuildLegacyStepDescription(JsonElement stepElement)
    {
        var type = stepElement.GetProperty("type").GetString();
        return type switch
        {
            "ExecuteSql" => "Выполнение SQL-запроса для получения данных по вопросу пользователя",
            "BuildChart" => "Подготовка данных для визуализации результата",
            "Explain" => "Краткое объяснение полученных данных",
            "Summarize" => "Сведение результатов шагов в единый вывод",
            "Answer" => "Подготовка финального ответа для пользователя",
            _ => null
        };
    }
}

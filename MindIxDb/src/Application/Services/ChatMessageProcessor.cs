using System.Text.Json;
using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Core.Models;
using MindixDb.Application.DTOs;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Entities;
using MindIxDb.Infrastructure.Observability;
using mindixdb.Infrastructure.DbContexts;

public class ChatMessageProcessor : IChatMessageProcessor
{
    private const int TablePreviewLimit = 30;
    private const string PrimaryRuntimeName = "chat_agent";
    private const string LegacyRuntimeName = "legacy";

    private readonly IAiProviderFactory _aiFactory;
    private readonly IChatSummaryService _chatSummaryService;
    private readonly Guid _botUserId;
    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly IEnumerable<IActionHandler> _handlers;
    private readonly IChatAgentAppService _chatAgentAppService;
    private readonly ILogger<ChatMessageProcessor> _logger;
    private readonly IHubContext<ChatHub> _hub;
    private readonly IPromptBuilder _promptBuilder;
    private readonly ISqlExecutor _sqlExecutor;
    private readonly LangfuseTracing _tracing;

    public ChatMessageProcessor(
        AppDbContext db,
        IHubContext<ChatHub> hub,
        IAiProviderFactory aiFactory,
        IPromptBuilder promptBuilder,
        IConfiguration config,
        ISqlExecutor sqlExecutor,
        IChatSummaryService chatSummaryService,
        IEnumerable<IActionHandler> handlers,
        IChatAgentAppService chatAgentAppService,
        ILogger<ChatMessageProcessor> logger,
        LangfuseTracing tracing)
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
        _chatAgentAppService = chatAgentAppService;
        _logger = logger;
        _tracing = tracing;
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

        var useChatAgentRuntime = _config.GetValue("AgentRuntime:UseChatAgent", true);

        _logger.LogInformation(
            "Chat runtime selection. ChatId: {ChatId}, PrimaryRuntime: {PrimaryRuntime}, UseChatAgentFlag: {UseChatAgentFlag}",
            userMessage.ChatId,
            PrimaryRuntimeName,
            useChatAgentRuntime);

        if (!useChatAgentRuntime)
        {
            return await RunLegacyRuntimeFallbackAsync(
                userMessage,
                botMessage,
                "feature flag explicitly disabled");
        }

        try
        {
            await UpdateStatus(botMessage.Id, "running:chat_agent", "chat agent primary runtime started");

            _logger.LogInformation(
                "Starting ChatAgent primary runtime. ChatId: {ChatId}, UserId: {UserId}",
                userMessage.ChatId,
                userMessage.SenderId);

            var result = await _chatAgentAppService.RunAsync(
                userMessage.ChatId,
                userMessage.Question ?? string.Empty,
                userMessage.SenderId,
                CancellationToken.None);

            if (!IsChatAgentResultUsable(result))
            {
                return await RunLegacyRuntimeFallbackAsync(
                    userMessage,
                    botMessage,
                    "chat agent result unusable");
            }

            ApplyChatAgentResultToBotMessage(botMessage, result, runtimeFallbackUsed: false, legacyReason: null);

            _logger.LogInformation(
                "Persisting ChatAgent compatibility artifacts (primary runtime). ChatId: {ChatId}, MessageId: {MessageId}",
                botMessage.ChatId,
                botMessage.Id);

            await PersistChatAgentCompatibilityArtifactsAsync(userMessage, botMessage, result);

            await _db.SaveChangesAsync();
            await UpdateStatus(
                botMessage.Id,
                $"completed:chat_agent:{result.Status}",
                $"chat agent primary runtime completed ({result.Status})");
            await UpdateMessage(botMessage);

            AddRuntimeDiagnosticsTags(PrimaryRuntimeName, runtimeFallbackUsed: false, legacyReason: null);

            _logger.LogInformation(
                "ChatAgent primary runtime completed. ChatId: {ChatId}, Status: {Status}, FinalAnswerLength: {FinalAnswerLength}",
                userMessage.ChatId,
                result.Status,
                botMessage.Answer?.Length ?? 0);

            return botMessage;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "ChatAgent primary runtime failed. ChatId: {ChatId}",
                userMessage.ChatId);

            return await RunLegacyRuntimeFallbackAsync(
                userMessage,
                botMessage,
                $"chat agent runtime failed: {ex.Message}");
        }
    }

    private async Task<Message> RunLegacyRuntimeFallbackAsync(
        Message userMessage,
        Message botMessage,
        string reason)
    {
        _logger.LogWarning(
            "Using legacy runtime fallback. ChatId: {ChatId}, Reason: {Reason}",
            userMessage.ChatId,
            reason);

        await UpdateStatus(botMessage.Id, "fallback:legacy", $"legacy runtime fallback: {reason}");
        AddRuntimeDiagnosticsTags(LegacyRuntimeName, runtimeFallbackUsed: true, legacyReason: reason);

        return await GenerateBotReplyLegacyAsync(userMessage, botMessage);
    }

    private async Task<Message> GenerateBotReplyLegacyAsync(Message userMessage, Message botMessage)
    {
        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var (projectId, databaseId) = await GetChatContextAsync(userMessage.ChatId);
            await AddChatContextTagsAsync(projectId, databaseId);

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
                .Select(e => new Step(
                    e.GetProperty("id").GetString()!,
                    e.GetProperty("type").GetString()!,
                    e.GetProperty("args")
                ))
                .ToList();

            foreach (var step in steps)
            {
                await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} started");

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

                    await _hub.Clients.Group("chat_" + botMessage.ChatId)
                        .SendAsync("stepCompleted", new
                        {
                            messageId = botMessage.Id,
                            stepId = step.Id,
                            type = step.Type,
                            status = "Success"
                        });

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

                    await EmitResultAsMessagePartAsync(
                        botMessage,
                        step,
                        result,
                        userMessage.Question,
                        projectId,
                        databaseId
                    );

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

    private async Task PersistChatAgentCompatibilityArtifactsAsync(
        Message userMessage,
        Message botMessage,
        ChatAgentResult result)
    {
        _logger.LogInformation(
            "Persisting ChatAgent compatibility artifacts. ChatId: {ChatId}, MessageId: {MessageId}",
            botMessage.ChatId,
            botMessage.Id);

        await PersistChatAgentStepsAsync(botMessage, result);
        await PersistChatAgentPartsAsync(userMessage, botMessage, result);
    }

    private async Task PersistChatAgentStepsAsync(Message botMessage, ChatAgentResult result)
    {
        var steps = result.Plan?.Steps;
        if (steps is null || steps.Count == 0)
        {
            _logger.LogInformation(
                "Skipping ChatAgent step persistence because plan steps are missing. MessageId: {MessageId}",
                botMessage.Id);
            return;
        }

        var persistedSteps = new List<MessageStep>();

        foreach (var step in steps)
        {
            var outputJson = TryBuildChatAgentStepOutputJson(step, result);

            persistedSteps.Add(new MessageStep
            {
                Id = Guid.NewGuid(),
                MessageId = botMessage.Id,
                StepId = step.StepId,
                Type = step.StepType.ToString(),
                ArgsJson = string.IsNullOrWhiteSpace(step.ArgumentsJson) ? "{}" : step.ArgumentsJson,
                OutputJson = outputJson,
                Status = MapAgentStepStatus(step.Status),
                StartedAt = step.StartedAt ?? botMessage.CreatedAt,
                FinishedAt = step.FinishedAt,
                Error = step.Error
            });
        }

        _db.MessageSteps.AddRange(persistedSteps);
        await _db.SaveChangesAsync();

        _logger.LogInformation(
            "ChatAgent compatibility MessageStep rows persisted. MessageId: {MessageId}, StepCount: {StepCount}",
            botMessage.Id,
            persistedSteps.Count);
    }

    private async Task PersistChatAgentPartsAsync(
        Message userMessage,
        Message botMessage,
        ChatAgentResult result)
    {
        await PersistChatAgentTextOrErrorPartAsync(botMessage, result);
        await PersistChatAgentTablePartAsync(userMessage, botMessage, result);
    }

    private async Task PersistChatAgentTextOrErrorPartAsync(Message botMessage, ChatAgentResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.FinalAnswer))
        {
            var textPayload = JsonSerializer.Serialize(new
            {
                stepId = "chat_agent_final",
                text = result.FinalAnswer
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text", textPayload);

            _logger.LogInformation(
                "ChatAgent compatibility Text part persisted. MessageId: {MessageId}",
                botMessage.Id);
            return;
        }

        if (result.Errors.Count > 0)
        {
            var errorPayload = JsonSerializer.Serialize(new
            {
                stepId = "chat_agent_final",
                message = string.Join("; ", result.Errors)
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Error", errorPayload);

            _logger.LogInformation(
                "ChatAgent compatibility Error part persisted. MessageId: {MessageId}",
                botMessage.Id);
            return;
        }

        _logger.LogInformation(
            "Skipping ChatAgent text/error part creation due to empty answer and errors. MessageId: {MessageId}",
            botMessage.Id);
    }

    private async Task PersistChatAgentTablePartAsync(
        Message userMessage,
        Message botMessage,
        ChatAgentResult result)
    {
        if (string.IsNullOrWhiteSpace(result.QueryResult) || result.ResultColumns.Count == 0)
        {
            _logger.LogInformation(
                "Skipping ChatAgent table artifact creation. MessageId: {MessageId}, HasQueryResult: {HasQueryResult}, ColumnCount: {ColumnCount}",
                botMessage.Id,
                !string.IsNullOrWhiteSpace(result.QueryResult),
                result.ResultColumns.Count);
            return;
        }

        try
        {
            var (projectId, databaseId) = await GetChatContextAsync(botMessage.ChatId);

            using var tableDoc = JsonDocument.Parse(result.QueryResult);
            var root = tableDoc.RootElement;

            if (!root.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
            {
                _logger.LogInformation(
                    "Skipping ChatAgent table artifact creation because rows are missing. MessageId: {MessageId}",
                    botMessage.Id);
                return;
            }

            var columnsJson = root.TryGetProperty("columns", out var columnsEl)
                ? columnsEl.GetRawText()
                : JsonSerializer.Serialize(result.ResultColumns);

            var rowsJson = rowsEl.GetRawText();
            var rowCount = root.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.ValueKind == JsonValueKind.Number
                ? rowCountEl.GetInt32()
                : result.ResultRowCount ?? rowsEl.GetArrayLength();

            var truncated = root.TryGetProperty("truncated", out var trEl) && trEl.ValueKind == JsonValueKind.True;

            var stepId = result.Plan.Steps
                .FirstOrDefault(step => step.StepType == AgentStepType.ExecuteSql)?.StepId
                ?? "chat_agent_execute_sql";

            var tableResult = new TableResult
            {
                Id = Guid.NewGuid(),
                MessageId = botMessage.Id,
                ChatId = botMessage.ChatId,
                ProjectId = projectId,
                DatabaseId = databaseId,
                StepId = stepId,
                ColumnsJson = columnsJson,
                RowsJson = rowsJson,
                RowCount = rowCount,
                Truncated = truncated,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(7)
            };

            _db.Set<TableResult>().Add(tableResult);
            await _db.SaveChangesAsync();

            var preview = new List<object?[]>(TablePreviewLimit);
            foreach (var row in rowsEl.EnumerateArray().Take(TablePreviewLimit))
            {
                var arr = JsonSerializer.Deserialize<object?[]>(row.GetRawText()) ?? Array.Empty<object?>();
                preview.Add(arr);
            }

            var tablePayload = JsonSerializer.Serialize(new
            {
                stepId,
                title = BuildTableTitle(userMessage.Question, stepId),
                columns = JsonSerializer.Deserialize<object>(columnsJson),
                tableRef = new
                {
                    resultId = tableResult.Id,
                    preview,
                    previewLimit = TablePreviewLimit,
                    rowCount,
                    truncated
                }
            });

            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Table", tablePayload);

            _logger.LogInformation(
                "ChatAgent compatibility TableResult and Table part persisted. MessageId: {MessageId}, RowCount: {RowCount}",
                botMessage.Id,
                rowCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to persist ChatAgent table compatibility artifacts. MessageId: {MessageId}",
                botMessage.Id);
        }
    }

    private string? TryBuildChatAgentStepOutputJson(AgentExecutionStep step, ChatAgentResult result)
    {
        try
        {
            if (result.Context.Metadata.TryGetValue($"step:{step.StepId}:result", out var stepResult) && stepResult is not null)
                return JsonSerializer.Serialize(stepResult);

            var fallback = new
            {
                step.StepId,
                stepType = step.StepType.ToString(),
                step.Status,
                step.Error
            };

            return JsonSerializer.Serialize(fallback);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to serialize ChatAgent step output payload. StepId: {StepId}",
                step.StepId);

            return null;
        }
    }

    private static string MapAgentStepStatus(AgentStepStatus status)
    {
        return status switch
        {
            AgentStepStatus.Completed => "Success",
            AgentStepStatus.Failed => "Failed",
            AgentStepStatus.Running => "Running",
            _ => "Pending"
        };
    }

    private static bool IsChatAgentResultUsable(ChatAgentResult? result)
    {
        if (result is null)
            return false;

        if (!string.IsNullOrWhiteSpace(result.FinalAnswer) ||
            !string.IsNullOrWhiteSpace(result.ValidatedSql) ||
            !string.IsNullOrWhiteSpace(result.GeneratedSql) ||
            !string.IsNullOrWhiteSpace(result.QueryResult) ||
            result.Errors.Count > 0)
        {
            return true;
        }

        return false;
    }

    private static void ApplyChatAgentResultToBotMessage(
        Message botMessage,
        ChatAgentResult result,
        bool runtimeFallbackUsed,
        string? legacyReason)
    {
        botMessage.Answer = string.IsNullOrWhiteSpace(result.FinalAnswer) ? "Готово." : result.FinalAnswer;
        botMessage.Query = result.ValidatedSql ?? result.GeneratedSql;

        botMessage.Status = result.Status == AgentRunStatus.Failed
            ? MessageStatus.Failed
            : MessageStatus.Success;

        botMessage.ErrorMessage = result.Status == AgentRunStatus.Failed && result.Errors.Count > 0
            ? string.Join("; ", result.Errors)
            : null;

        botMessage.AiAnswer = JsonSerializer.Serialize(new
        {
            runtime = "chat-agent",
            runtime_primary = PrimaryRuntimeName,
            runtime_final = PrimaryRuntimeName,
            runtime_fallback_used = runtimeFallbackUsed,
            runtime_legacy_reason = legacyReason,
            status = result.Status.ToString(),
            planId = result.PlanId,
            result.FinalAnswer,
            result.GeneratedSql,
            result.ValidatedSql,
            result.ResultRowCount,
            result.ResultColumns,
            result.QueryResult,
            result.Errors
        });
    }

    private static void AddRuntimeDiagnosticsTags(string finalRuntime, bool runtimeFallbackUsed, string? legacyReason)
    {
        var activity = Activity.Current;
        if (activity == null) return;

        activity.SetTag("runtime.primary", PrimaryRuntimeName);
        activity.SetTag("runtime.final", finalRuntime);
        activity.SetTag("runtime.fallback_used", runtimeFallbackUsed);

        if (!string.IsNullOrWhiteSpace(legacyReason))
            activity.SetTag("runtime.legacy_reason", legacyReason);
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

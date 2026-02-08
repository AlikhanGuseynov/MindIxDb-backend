using System.Text.Json;
using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MindixDb.Application.DTOs;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Entities;
using MindIxDb.Infrastructure.Observability;
using mindixdb.Infrastructure.DbContexts;

public class ChatMessageProcessor : IChatMessageProcessor
{
    private const int TablePreviewLimit = 30;
    private const int MaxStepsPerPlan = 20;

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
    private readonly IIntentAnalyzer _intentAnalyzer;
    private readonly IPreflightChecker _preflightChecker;
    private readonly IStepExecutor _stepExecutor;
    private readonly IStructuredContextService _contextService;
    private readonly ILogger<ChatMessageProcessor> _logger;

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
        IIntentAnalyzer intentAnalyzer,
        IPreflightChecker preflightChecker,
        IStepExecutor stepExecutor,
        IStructuredContextService contextService,
        ILogger<ChatMessageProcessor> logger)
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
        _intentAnalyzer = intentAnalyzer;
        _preflightChecker = preflightChecker;
        _stepExecutor = stepExecutor;
        _contextService = contextService;
        _logger = logger;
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

            return botMessage;
        }
        finally
        {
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

            var schema = await _promptBuilder.BuildSchemaDescription(projectId, databaseId, userMessage.SenderId);

            // Load structured context (with legacy migration)
            var structuredCtx = await _contextService.GetOrCreateAsync(userMessage.ChatId, CancellationToken.None);

            // ═══════════════════════════════════════════════════
            // PHASE 1: Intent Analysis
            // ═══════════════════════════════════════════════════
            await UpdateStatus(botMessage.Id, "analyzing", "Analyzing intent...");
            _logger.LogInformation("Phase 1: Analyzing intent for chat {ChatId}", userMessage.ChatId);

            var intent = await _intentAnalyzer.AnalyzeAsync(
                userMessage.Question!,
                structuredCtx.SummaryText,
                schema,
                CancellationToken.None);

            // If clarification is needed, ask user and exit early
            if (intent.NeedsClarification)
            {
                _logger.LogInformation("Intent needs clarification: {Ambiguities}",
                    string.Join("; ", intent.Ambiguities));

                var clarificationText = "Мне нужно уточнить несколько моментов:\n\n" +
                    string.Join("\n", intent.Ambiguities.Select(a => $"• {a}"));

                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                    JsonSerializer.Serialize(new { stepId = "clarification", text = clarificationText }));

                botMessage.Status = MessageStatus.Success;
                botMessage.Answer = clarificationText;
                await _db.SaveChangesAsync();
                await UpdateMessage(botMessage);
                return botMessage;
            }

            // ═══════════════════════════════════════════════════
            // PHASE 2: Pre-flight Checks
            // ═══════════════════════════════════════════════════
            await UpdateStatus(botMessage.Id, "preflight", "Running pre-flight checks...");
            _logger.LogInformation("Phase 2: Pre-flight checks for chat {ChatId}", userMessage.ChatId);

            var preflight = await _preflightChecker.CheckAsync(
                intent, databaseId, schema, CancellationToken.None);

            // If blockers found, report and exit
            if (!preflight.CanProceed)
            {
                _logger.LogWarning("Pre-flight blocked: {Blockers}", string.Join("; ", preflight.Blockers));

                var blockerText = "Не могу выполнить запрос:\n\n" +
                    string.Join("\n", preflight.Blockers.Select(b => $"• {b}"));

                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                    JsonSerializer.Serialize(new { stepId = "preflight", text = blockerText }));

                botMessage.Status = MessageStatus.Failed;
                botMessage.ErrorMessage = string.Join("; ", preflight.Blockers);
                await _db.SaveChangesAsync();
                await UpdateMessage(botMessage);
                return botMessage;
            }

            // Emit warnings as a Text part
            if (preflight.Warnings.Count > 0)
            {
                var warningText = string.Join("\n", preflight.Warnings.Select(w => $"⚠ {w}"));
                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                    JsonSerializer.Serialize(new { stepId = "preflight-warnings", text = warningText }));
            }

            // ═══════════════════════════════════════════════════
            // PHASE 3: Planning (AI generates step plan)
            // ═══════════════════════════════════════════════════
            await UpdateStatus(botMessage.Id, "planning", "Building execution plan...");
            _logger.LogInformation("Phase 3: Planning for chat {ChatId}", userMessage.ChatId);

            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var intro = _promptBuilder.BuildIntro();
            var rules = "Только SELECT; всегда LIMIT; JSON строго по схеме;";

            // Use structured context summary instead of legacy
            var prompt = _promptBuilder.BuildOrchestrationPrompt(
                userMessage.Question!,
                intro,
                schema,
                rules,
                structuredCtx.SummaryText
            );

            var raw = await ai.GenerateAnswerAsync(prompt);
            botMessage.AiAnswer = raw;

            // Parse and validate AI plan
            var plan = ParseAndValidatePlan(raw);
            if (!plan.IsValid)
            {
                _logger.LogWarning("Plan validation failed: {Errors}", string.Join("; ", plan.ValidationErrors));
                throw new Exception("Plan validation failed: " + string.Join("; ", plan.ValidationErrors));
            }

            var orchestrationCtx = new OrchestrationContext
            {
                ProjectId = projectId,
                DatabaseId = databaseId,
                UserId = userMessage.SenderId
            };

            // ═══════════════════════════════════════════════════
            // PHASE 4: Execution with Checkpoints
            // ═══════════════════════════════════════════════════
            await UpdateStatus(botMessage.Id, "executing", "Executing plan...");
            _logger.LogInformation("Phase 4: Executing {StepCount} steps for chat {ChatId}",
                plan.Steps.Count, userMessage.ChatId);

            var failedStepIds = new HashSet<string>();
            string? lastSuccessfulSql = null;

            foreach (var plannedStep in plan.Steps)
            {
                var step = plannedStep.Step;

                // Check if this step should be skipped (dependency failed)
                if (plannedStep.DependsOn.Any(dep => failedStepIds.Contains(dep)))
                {
                    plannedStep.Skipped = true;
                    plannedStep.SkipReason = "Dependency step failed";
                    _logger.LogInformation("Skipping step {StepId}: dependency failed", step.Id);

                    await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                        JsonSerializer.Serialize(new
                        {
                            stepId = step.Id,
                            text = $"Шаг {step.Id} ({step.Type}) пропущен: зависимый шаг не выполнен."
                        }));
                    continue;
                }

                await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} started");

                // Handle Answer step inline (no AI call needed)
                if (string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase))
                {
                    var persisted = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);
                    var answerText = ExtractAnswerText(step.Args);
                    var result = new StepResult(StepId: step.Id, Type: "Answer", Text: answerText, Data: null);
                    orchestrationCtx.Results[step.Id] = result;
                    await PersistStepFinishAsync(persisted, "Success", result, null);

                    await EmitResultAsMessagePartAsync(botMessage, step, result,
                        userMessage.Question, projectId, databaseId);
                    await EmitStepCompletedAsync(botMessage, step, "Success");
                    continue;
                }

                // Execute step with checkpoints via StepExecutor
                var persistedStep = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                var execResult = await _stepExecutor.ExecuteWithCheckpointsAsync(
                    plannedStep, orchestrationCtx, preflight.PredictedEdgeCases, CancellationToken.None);

                if (execResult.Success && execResult.Result != null)
                {
                    orchestrationCtx.Results[step.Id] = execResult.Result;
                    await PersistStepFinishAsync(persistedStep, "Success", execResult.Result, null);

                    // Track last successful SQL
                    if (string.Equals(step.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase) &&
                        step.Args.TryGetProperty("sql", out var sqlEl))
                    {
                        lastSuccessfulSql = sqlEl.GetString();
                    }

                    await EmitResultAsMessagePartAsync(botMessage, step, execResult.Result,
                        userMessage.Question, projectId, databaseId);

                    // Emit notes from checkpoint validation
                    if (execResult.Notes.Count > 0)
                    {
                        var notesText = string.Join("\n", execResult.Notes.Select(n => $"ℹ {n}"));
                        await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                            JsonSerializer.Serialize(new { stepId = $"{step.Id}-notes", text = notesText }));
                    }

                    await EmitStepCompletedAsync(botMessage, step, "Success");
                }
                else
                {
                    // Step failed — record but DON'T throw (continue with other steps)
                    failedStepIds.Add(step.Id);
                    await PersistStepFinishAsync(persistedStep, "Failed", null, execResult.Error);

                    await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Error",
                        JsonSerializer.Serialize(new { stepId = step.Id, message = execResult.Error }));

                    await EmitStepCompletedAsync(botMessage, step, "Failed");

                    _logger.LogWarning("Step {StepId} failed: {Error}, continuing with remaining steps",
                        step.Id, execResult.Error);
                }
            }

            // ═══════════════════════════════════════════════════
            // PHASE 5: Response Formation
            // ═══════════════════════════════════════════════════
            _logger.LogInformation("Phase 5: Forming response for chat {ChatId}", userMessage.ChatId);

            // Determine overall status
            var totalSteps = plan.Steps.Count(s => !s.Skipped);
            var successSteps = totalSteps - failedStepIds.Count;

            if (failedStepIds.Count == 0)
            {
                botMessage.Status = MessageStatus.Success;
            }
            else if (successSteps > 0)
            {
                // Partial success — still mark as Success but note failures
                botMessage.Status = MessageStatus.Success;
            }
            else
            {
                botMessage.Status = MessageStatus.Failed;
                botMessage.ErrorMessage = "All steps failed";
            }

            // Build final answer: Summarize > last text > fallback
            botMessage.Answer =
                orchestrationCtx.Results.Values
                    .LastOrDefault(r => string.Equals(r.Type, "Summarize", StringComparison.OrdinalIgnoreCase))?.Text
                ?? orchestrationCtx.Results.Values.LastOrDefault(r => !string.IsNullOrWhiteSpace(r.Text))?.Text
                ?? "Готово.";

            // ═══════════════════════════════════════════════════
            // PHASE 6: Context Update
            // ═══════════════════════════════════════════════════
            _logger.LogInformation("Phase 6: Updating context for chat {ChatId}", userMessage.ChatId);

            try
            {
                await _contextService.UpdateAfterExecutionAsync(
                    userMessage.ChatId,
                    intent,
                    orchestrationCtx,
                    lastSuccessfulSql,
                    CancellationToken.None);

                // Emit suggestions if available
                var updatedCtx = await _contextService.GetOrCreateAsync(userMessage.ChatId, CancellationToken.None);
                if (!string.IsNullOrWhiteSpace(updatedCtx.SuggestionsJson))
                {
                    try
                    {
                        var suggestions = JsonSerializer.Deserialize<List<string>>(updatedCtx.SuggestionsJson);
                        if (suggestions is { Count: > 0 })
                        {
                            var suggestionsText = "Возможные следующие вопросы:\n" +
                                string.Join("\n", suggestions.Select(s => $"• {s}"));
                            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                                JsonSerializer.Serialize(new { stepId = "suggestions", text = suggestionsText }));
                        }
                    }
                    catch (JsonException)
                    {
                        // Ignore malformed suggestions
                    }
                }
            }
            catch (Exception ex)
            {
                // Context update failure should not fail the response
                _logger.LogWarning(ex, "Failed to update structured context for chat {ChatId}", userMessage.ChatId);
            }
        }
        catch (Exception ex)
        {
            botMessage.Status = MessageStatus.Failed;
            botMessage.ErrorMessage = ex.Message;
            _logger.LogError(ex, "GenerateBotReplyAsync failed for chat {ChatId}", userMessage.ChatId);
        }

        await _db.SaveChangesAsync();
        await UpdateMessage(botMessage);
        return botMessage;
    }

    /// <summary>
    /// Parses AI JSON response and validates the execution plan.
    /// </summary>
    private static ExecutionPlan ParseAndValidatePlan(string raw)
    {
        var errors = new List<string>();
        List<Step> steps;

        try
        {
            using var doc = JsonDocument.Parse(raw);

            if (!doc.RootElement.TryGetProperty("steps", out var stepsEl) ||
                stepsEl.ValueKind != JsonValueKind.Array)
            {
                return new ExecutionPlan { ValidationErrors = { "AI response missing 'steps' array" } };
            }

            steps = stepsEl.EnumerateArray()
                .Select(e => new Step(
                    e.GetProperty("id").GetString()!,
                    e.GetProperty("type").GetString()!,
                    e.GetProperty("args").Clone()
                ))
                .ToList();
        }
        catch (Exception ex)
        {
            return new ExecutionPlan { ValidationErrors = { $"Failed to parse AI JSON: {ex.Message}" } };
        }

        // Validate step count
        if (steps.Count == 0)
            errors.Add("Plan has no steps");
        if (steps.Count > MaxStepsPerPlan)
            errors.Add($"Plan has {steps.Count} steps, max is {MaxStepsPerPlan}");

        // Validate unique IDs
        var ids = new HashSet<string>();
        foreach (var step in steps)
        {
            if (!ids.Add(step.Id))
                errors.Add($"Duplicate step ID: {step.Id}");
        }

        // Validate known types
        var knownTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "ExecuteSql", "BuildChart", "Explain", "Summarize", "Answer" };
        foreach (var step in steps)
        {
            if (!knownTypes.Contains(step.Type))
                errors.Add($"Unknown step type: {step.Type}");
        }

        // Build planned steps with dependency tracking
        var planned = new List<PlannedStep>();
        foreach (var step in steps)
        {
            var deps = new List<string>();

            // Extract dependencies from sourceStepId
            if (step.Args.TryGetProperty("sourceStepId", out var srcEl) &&
                srcEl.ValueKind == JsonValueKind.String)
            {
                var srcId = srcEl.GetString();
                if (!string.IsNullOrWhiteSpace(srcId))
                    deps.Add(srcId);
            }

            // Extract dependencies from "use" array
            if (step.Args.TryGetProperty("use", out var useEl) &&
                useEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var u in useEl.EnumerateArray())
                {
                    var uid = u.GetString();
                    if (!string.IsNullOrWhiteSpace(uid))
                        deps.Add(uid);
                }
            }

            // Validate that dependencies reference earlier steps
            foreach (var dep in deps)
            {
                if (!ids.Contains(dep))
                    errors.Add($"Step {step.Id} depends on unknown step {dep}");
            }

            planned.Add(new PlannedStep { Step = step, DependsOn = deps });
        }

        return new ExecutionPlan { Steps = planned, ValidationErrors = errors };
    }

    private static string ExtractAnswerText(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object)
            return string.Empty;

        if (args.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
            return textEl.GetString() ?? string.Empty;

        if (args.TryGetProperty("question", out var qEl) && qEl.ValueKind == JsonValueKind.String)
            return qEl.GetString() ?? string.Empty;

        return string.Empty;
    }

    private async Task EmitStepCompletedAsync(Message botMessage, Step step, string status)
    {
        await _hub.Clients.Group("chat_" + botMessage.ChatId)
            .SendAsync("stepCompleted", new
            {
                messageId = botMessage.Id,
                stepId = step.Id,
                type = step.Type,
                status
            });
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
    /// Converts StepResult into MessagePart and pushes to UI.
    /// </summary>
    private async Task EmitResultAsMessagePartAsync(
        Message botMessage,
        Step step,
        StepResult result,
        string? userQuestion,
        long projectId,
        long databaseId)
    {
        // 1) ExecuteSql -> Table
        if (string.Equals(result.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
        {
            if (result.Data is string tableJson)
            {
                var title = BuildTableTitle(userQuestion, step.Id);
                var payloadJson = await BuildAndPersistTableRefPayloadAsync(
                    botMessage, step, title, tableJson, projectId, databaseId, TablePreviewLimit);
                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Table", payloadJson);
                return;
            }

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

        // 2) BuildChart -> Chart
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
                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                    JsonSerializer.Serialize(new { stepId = step.Id, text = result.Text }));
            }
            return;
        }

        // 3) Text results (Answer, Explain, Summarize)
        if (!string.IsNullOrWhiteSpace(result.Text))
        {
            await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                JsonSerializer.Serialize(new { stepId = step.Id, text = result.Text }));
        }
    }

    private static string BuildTableTitle(string? userQuestion, string stepId) => $"Result ({stepId})";
    private static string BuildChartTitle(string? userQuestion, string stepId) => $"Chart ({stepId})";

    private async Task<string> BuildAndPersistTableRefPayloadAsync(
        Message botMessage, Step step, string title, string tableJson,
        long projectId, long databaseId, int previewLimit)
    {
        using var tableDoc = JsonDocument.Parse(tableJson);
        var root = tableDoc.RootElement;

        if (!root.TryGetProperty("columns", out var columnsEl))
            throw new Exception("ExecuteSql result missing 'columns'");
        if (!root.TryGetProperty("rows", out var rowsEl))
            throw new Exception("ExecuteSql result missing 'rows'");

        var rowCount = root.TryGetProperty("rowCount", out var rcEl) && rcEl.ValueKind == JsonValueKind.Number
            ? rcEl.GetInt32()
            : rowsEl.ValueKind == JsonValueKind.Array ? rowsEl.GetArrayLength() : 0;

        var truncated = root.TryGetProperty("truncated", out var trEl) && trEl.ValueKind == JsonValueKind.True;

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

        return JsonSerializer.Serialize(new
        {
            stepId = step.Id,
            title,
            columns = JsonSerializer.Deserialize<object>(columnsEl.GetRawText()),
            tableRef = new { resultId = tableResult.Id, preview, previewLimit, rowCount, truncated }
        });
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

        await _hub.Clients.Group("chat_" + chatId).SendAsync("messagePartAdded", dto);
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

        await _hub.Clients.Group("chat_" + chatId).SendAsync("stepStarted", ms.ToDto());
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

        await _hub.Clients.Group("chat_" + chatId).SendAsync("updateMessage", res);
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

        await _hub.Clients.Group("chat_" + chatId).SendAsync("updateStatus", dto);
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

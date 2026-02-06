using System.Text.Json;
using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MindixDb.Application.DTOs;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Entities;
using MindIxDb.Infrastructure.Observability;
using mindixdb.Infrastructure.DbContexts;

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
    private readonly IAgentExecutionStateStore _agentStore;
    private readonly IAgentLoopController _agentController;
    private readonly IReplanApplier _replanApplier;
    private readonly IAgentFinalCheckService _finalCheckService;
    private readonly IAgentFinalAnswerBuilder _finalAnswerBuilder;
    private readonly ILlmSafeTablePayloadBuilder _llmSafeTablePayloadBuilder;
    private readonly IAgentLoopResumeService _agentLoopResumeService;
    private readonly IAgentStateMutator _stateMutator;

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
        IAgentExecutionStateStore agentStore,
        IAgentLoopController agentController,
        IReplanApplier replanApplier,
        IAgentFinalCheckService finalCheckService,
        IAgentFinalAnswerBuilder finalAnswerBuilder,
        ILlmSafeTablePayloadBuilder llmSafeTablePayloadBuilder,
        IAgentLoopResumeService agentLoopResumeService,
        IAgentStateMutator stateMutator)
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
        _agentStore = agentStore;
        _agentController = agentController;
        _replanApplier = replanApplier;
        _finalCheckService = finalCheckService;
        _finalAnswerBuilder = finalAnswerBuilder;
        _llmSafeTablePayloadBuilder = llmSafeTablePayloadBuilder;
        _agentLoopResumeService = agentLoopResumeService;
        _stateMutator = stateMutator;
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

            var agentLoopEnabled = _config.GetValue("AgentLoop:Enabled", false);
            var rolloutPhase = _config.GetValue("AgentLoop:RolloutPhase", 0);

            Message botMessage;
            if (agentLoopEnabled && rolloutPhase >= 2)
            {
                botMessage = await GenerateBotReplyAgentLoopAsync(userMessage);
            }
            else
            {
                botMessage = await GenerateBotReplyAsync(userMessage);
                if (agentLoopEnabled && rolloutPhase == 1)
                    await PersistShadowStateAsync(userMessage, botMessage, CancellationToken.None);
            }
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


    public async Task<Message?> ResumeAgentLoopAsync(long chatId, Guid senderId, Guid botMessageId, string userInput)
    {
        if (!_config.GetValue("AgentLoop:Enabled", false))
            return null;

        var resumed = await _agentLoopResumeService.ResumeAsync(botMessageId, userInput, CancellationToken.None);
        if (resumed == null)
            return null;

        var botMessage = await _db.Messages.FirstOrDefaultAsync(m => m.Id == botMessageId && m.ChatId == chatId);
        if (botMessage == null)
            return null;

        if (resumed.Plan.Status != AgentPlanStatus.Active)
            return botMessage;

        return await ContinueAgentLoopAsync(botMessage, resumed, senderId, CancellationToken.None);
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
                    e.GetProperty("args").Clone()
                ))
                .ToList();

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

                    // Отправка блока ответа (Text/Table/Chart) в UI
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


    private async Task<Message> GenerateBotReplyAgentLoopAsync(Message userMessage)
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
            await AddChatContextTagsAsync(projectId, databaseId);

            var intro = _promptBuilder.BuildIntro();
            var schema = await _promptBuilder.BuildSchemaDescription(projectId, databaseId, userMessage.SenderId);
            var rules = "Только SELECT; всегда LIMIT; JSON строго по схеме;";
            var summaryWindow = _config.GetValue("Chat:SummaryRecentWindow", 12);
            var chatSummary =
                await _chatSummaryService.EnsureUpToDateAsync(userMessage.ChatId, summaryWindow, CancellationToken.None);
            var prompt = _promptBuilder.BuildOrchestrationPrompt(userMessage.Question!, intro, schema, rules, chatSummary);

            var raw = await ai.GenerateAnswerAsync(prompt);
            botMessage.AiAnswer = raw;

            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("steps", out var stepsEl) || stepsEl.ValueKind != JsonValueKind.Array)
                throw new Exception("AI orchestration JSON missing 'steps' array.");

            var steps = stepsEl.EnumerateArray()
                .Select(e => new Step(e.GetProperty("id").GetString()!, e.GetProperty("type").GetString()!, e.GetProperty("args").Clone()))
                .ToList();

            var state = BuildInitialAgentState(userMessage, botMessage, steps);
            await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, CancellationToken.None);

            var ctx = new OrchestrationContext { ProjectId = projectId, DatabaseId = databaseId, UserId = userMessage.SenderId };

            var maxIterations = _config.GetValue("AgentLoop:MaxIterations", 30);
            var rolloutPhase = _config.GetValue("AgentLoop:RolloutPhase", 5);
            var replanEnabled = rolloutPhase >= 3 && _config.GetValue("AgentLoop:ReplanEnabled", false);
            var askUserEnabled = rolloutPhase >= 4 && _config.GetValue("AgentLoop:AskUserEnabled", false);
            var finalCheckEnabled = rolloutPhase >= 5 && _config.GetValue("AgentLoop:FinalCheckEnabled", false);
            var controllerLlmEnabled = rolloutPhase >= 6 && _config.GetValue("AgentLoop:ControllerLlmDecisionEnabled", false);

            AgentLoopStepResult? lastResult = null;
            ControllerDecisionType lastDecision = ControllerDecisionType.Stop;
            var iteration = 0;

            while (iteration < maxIterations)
            {
                iteration++;

                var nextStepId = state.Plan.StepOrder.FirstOrDefault(id =>
                    state.Steps.TryGetValue(id, out var st) && st.Status == AgentPlanStepStatus.Pending);
                if (nextStepId == null) break;

                var planStep = state.Steps[nextStepId];
                var step = new Step(planStep.StepId, planStep.Type, planStep.Args);
                state = _stateMutator.MarkStepRunning(state, step.Id);

                await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} started");
                var persistedStep = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                try
                {
                    var result = await ExecuteStepWithLlmSafetyAsync(step, state, ctx, ai, CancellationToken.None);

                    ctx.Results[step.Id] = result;
                    await PersistStepFinishAsync(persistedStep, "Success", result, null);
                    await EmitResultAsMessagePartAsync(botMessage, step, result, userMessage.Question, projectId, databaseId);
                    await _hub.Clients.Group("chat_" + botMessage.ChatId)
                        .SendAsync("stepCompleted", new { messageId = botMessage.Id, stepId = step.Id, type = step.Type, status = "Success" });

                    state = _stateMutator.MarkStepFinished(state, step.Id, AgentPlanStepStatus.Success, null);
                    state.LastCompletedStepId = step.Id;
                    lastResult = BuildAgentStepResult(step, result, projectId, databaseId);
                    state.StepResults[step.Id] = lastResult;
                    state.DoneCriteria = EvaluateDoneCriteria(state.DoneCriteria, state.StepResults);
                }
                catch (Exception ex)
                {
                    await PersistStepFinishAsync(persistedStep, "Failed", null, ex.Message);
                    await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Error", JsonSerializer.Serialize(new { stepId = step.Id, message = ex.Message }));

                    state = _stateMutator.MarkStepFinished(state, step.Id, AgentPlanStepStatus.Failed, ex.Message);
                    lastResult = new AgentLoopStepResult(step.Id, step.Type, AgentStepResultStatus.Failed, ex.Message,
                        new { error = true }, new[] { "ERROR" }, null, null, DateTime.UtcNow);
                    state.StepResults[step.Id] = lastResult;
                    state.DoneCriteria = EvaluateDoneCriteria(state.DoneCriteria, state.StepResults);
                }

                var decision = await _agentController.DecideAsync(
                    state,
                    lastResult,
                    replanEnabled,
                    askUserEnabled,
                    controllerLlmEnabled,
                    maxIterations,
                    iteration,
                    ai,
                    CancellationToken.None);

                await _agentStore.SaveDecisionAsync(botMessage.Id, state.Plan.PlanId, decision, CancellationToken.None);
                lastDecision = decision.Decision;

                if (decision.Decision == ControllerDecisionType.Replan && replanEnabled)
                {
                    var (newState, ops) = _replanApplier.Apply(state, decision.ReplanOps, decision.StepId, state.Plan.Version);
                    state = newState;
                    await _agentStore.SaveReplanAtomicallyAsync(botMessage.Id, botMessage.ChatId, state, ops, CancellationToken.None);
                    continue;
                }

                var decisionApplied = ApplyControllerDecision(state, decision, askUserEnabled);
                state = decisionApplied.State;

                if (decisionApplied.AskUserPayloadToEmit != null)
                {
                    await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, CancellationToken.None);
                    await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                        JsonSerializer.Serialize(new { stepId = decision.StepId, text = decisionApplied.AskUserPayloadToEmit.Question }));

                    if (decisionApplied.ShouldBreakLoop)
                        break;
                }

                if (decisionApplied.ShouldBreakLoop)
                    break;

                await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, CancellationToken.None);
            }

            AgentFinalCheckResult? finalCheck = null;
            if (finalCheckEnabled && lastDecision == ControllerDecisionType.Stop)
            {
                finalCheck = _finalCheckService.Evaluate(state);
                await _agentStore.SaveFinalCheckAsync(botMessage.Id, finalCheck, CancellationToken.None);
            }

            botMessage.Status = state.Plan.Status == AgentPlanStatus.Paused ? MessageStatus.Answering : MessageStatus.Success;
            if (lastDecision == ControllerDecisionType.Stop)
            {
                var checkForAnswer = finalCheck ?? _finalCheckService.Evaluate(state);
                botMessage.Answer = _finalAnswerBuilder.Build(state, checkForAnswer);
            }
            else if (state.PendingQuestion != null)
            {
                botMessage.Answer = state.PendingQuestion.Question;
            }
            else
            {
                botMessage.Answer = "Обработка продолжается.";
            }

            await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, CancellationToken.None);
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


    private sealed record DecisionApplyResult(AgentExecutionState State, AskUserPayload? AskUserPayloadToEmit, bool ShouldBreakLoop);

    private DecisionApplyResult ApplyControllerDecision(AgentExecutionState state, AgentControllerDecision decision, bool askUserEnabled)
    {
        if (decision.Decision == ControllerDecisionType.AskUser && askUserEnabled && decision.AskUserPayload != null)
        {
            var paused = _stateMutator.ApplyDecision(state, decision);
            var shouldBreak = decision.AskUserPayload.Mode == AskUserMode.Blocking;
            return new DecisionApplyResult(paused, decision.AskUserPayload, shouldBreak);
        }

        if (decision.Decision == ControllerDecisionType.Stop)
            return new DecisionApplyResult(_stateMutator.ApplyDecision(state, decision), null, true);

        return new DecisionApplyResult(state, null, false);
    }

    private async Task PersistShadowStateAsync(Message userMessage, Message botMessage, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var stepId = "shadow_answer";
        var state = new AgentExecutionState
        {
            Goal = new AgentGoal(Guid.NewGuid().ToString("N"), userMessage.ChatId, botMessage.Id, userMessage.Question ?? string.Empty,
                (userMessage.Question ?? string.Empty).Trim(), now, "system"),
            DoneCriteria = new List<AgentDoneCriteria>
            {
                new("answered", DoneCriteriaType.AnsweredUserQuestion, null, true, DoneCriteriaStatus.Satisfied, now, new[] { stepId })
            },
            Plan = new AgentPlan(Guid.NewGuid().ToString("N"), 1, AgentPlanStatus.Completed, now, now, new[] { stepId }, stepId),
            Steps = new Dictionary<string, AgentPlanStep>
            {
                [stepId] = new AgentPlanStep(stepId, "Answer", JsonSerializer.SerializeToElement(new { }), null, Array.Empty<string>(),
                    AgentPlanStepStatus.Success, 1, now, now, null)
            },
            StepResults = new Dictionary<string, AgentLoopStepResult>
            {
                [stepId] = new AgentLoopStepResult(stepId, "Answer", AgentStepResultStatus.Success, botMessage.Answer,
                    new { shadowMode = true }, Array.Empty<string>(), null, null, now)
            },
            LastCompletedStepId = stepId,
            UpdatedAtUtc = now
        };

        await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, ct);
    }

    private async Task<Message> ContinueAgentLoopAsync(Message botMessage, AgentExecutionState state, Guid senderId, CancellationToken ct)
    {
        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var (projectId, databaseId) = await GetChatContextAsync(botMessage.ChatId);
            await AddChatContextTagsAsync(projectId, databaseId);

            var ctx = new OrchestrationContext { ProjectId = projectId, DatabaseId = databaseId, UserId = senderId };
            var maxIterations = _config.GetValue("AgentLoop:MaxIterations", 30);
            var rolloutPhase = _config.GetValue("AgentLoop:RolloutPhase", 5);
            var replanEnabled = rolloutPhase >= 3 && _config.GetValue("AgentLoop:ReplanEnabled", false);
            var askUserEnabled = rolloutPhase >= 4 && _config.GetValue("AgentLoop:AskUserEnabled", false);
            var finalCheckEnabled = rolloutPhase >= 5 && _config.GetValue("AgentLoop:FinalCheckEnabled", false);
            var controllerLlmEnabled = rolloutPhase >= 6 && _config.GetValue("AgentLoop:ControllerLlmDecisionEnabled", false);

            AgentLoopStepResult? lastResult = null;
            ControllerDecisionType lastDecision = ControllerDecisionType.Continue;
            var iteration = 0;

            while (iteration < maxIterations)
            {
                iteration++;
                var nextStepId = state.Plan.StepOrder.FirstOrDefault(id =>
                    state.Steps.TryGetValue(id, out var st) && st.Status == AgentPlanStepStatus.Pending);
                if (nextStepId == null) break;

                var planStep = state.Steps[nextStepId];
                var step = new Step(planStep.StepId, planStep.Type, planStep.Args);
                state = _stateMutator.MarkStepRunning(state, step.Id);

                await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} resumed");
                var persistedStep = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                try
                {
                    var result = await ExecuteStepWithLlmSafetyAsync(step, state, ctx, ai, ct);
                    ctx.Results[step.Id] = result;
                    await PersistStepFinishAsync(persistedStep, "Success", result, null);
                    await EmitResultAsMessagePartAsync(botMessage, step, result, state.Goal.UserPrompt, projectId, databaseId);
                    await _hub.Clients.Group("chat_" + botMessage.ChatId)
                        .SendAsync("stepCompleted", new { messageId = botMessage.Id, stepId = step.Id, type = step.Type, status = "Success" });

                    state = _stateMutator.MarkStepFinished(state, step.Id, AgentPlanStepStatus.Success, null);
                    state.LastCompletedStepId = step.Id;
                    lastResult = BuildAgentStepResult(step, result, projectId, databaseId);
                    state.StepResults[step.Id] = lastResult;
                    state.DoneCriteria = EvaluateDoneCriteria(state.DoneCriteria, state.StepResults);
                }
                catch (Exception ex)
                {
                    await PersistStepFinishAsync(persistedStep, "Failed", null, ex.Message);
                    await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Error", JsonSerializer.Serialize(new { stepId = step.Id, message = ex.Message }));
                    state = _stateMutator.MarkStepFinished(state, step.Id, AgentPlanStepStatus.Failed, ex.Message);
                    lastResult = new AgentLoopStepResult(step.Id, step.Type, AgentStepResultStatus.Failed, ex.Message,
                        new { error = true }, new[] { "ERROR" }, null, null, DateTime.UtcNow);
                    state.StepResults[step.Id] = lastResult;
                    state.DoneCriteria = EvaluateDoneCriteria(state.DoneCriteria, state.StepResults);
                }

                var decision = await _agentController.DecideAsync(state, lastResult, replanEnabled, askUserEnabled, controllerLlmEnabled,
                    maxIterations, iteration, ai, ct);
                await _agentStore.SaveDecisionAsync(botMessage.Id, state.Plan.PlanId, decision, ct);
                lastDecision = decision.Decision;

                if (decision.Decision == ControllerDecisionType.Replan && replanEnabled)
                {
                    var (newState, ops) = _replanApplier.Apply(state, decision.ReplanOps, decision.StepId, state.Plan.Version);
                    state = newState;
                    await _agentStore.SaveReplanAtomicallyAsync(botMessage.Id, botMessage.ChatId, state, ops, ct);
                    continue;
                }

                var applied = ApplyControllerDecision(state, decision, askUserEnabled);
                state = applied.State;
                if (applied.AskUserPayloadToEmit != null)
                {
                    await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, ct);
                    await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text",
                        JsonSerializer.Serialize(new { stepId = decision.StepId, text = applied.AskUserPayloadToEmit.Question }));
                }

                if (applied.ShouldBreakLoop)
                    break;

                await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, ct);
            }

            AgentFinalCheckResult? finalCheck = null;
            if (finalCheckEnabled && lastDecision == ControllerDecisionType.Stop)
            {
                finalCheck = _finalCheckService.Evaluate(state);
                await _agentStore.SaveFinalCheckAsync(botMessage.Id, finalCheck, ct);
            }

            botMessage.Status = state.Plan.Status == AgentPlanStatus.Paused ? MessageStatus.Answering : MessageStatus.Success;
            if (lastDecision == ControllerDecisionType.Stop)
            {
                var checkForAnswer = finalCheck ?? _finalCheckService.Evaluate(state);
                botMessage.Answer = _finalAnswerBuilder.Build(state, checkForAnswer);
            }
            else if (state.PendingQuestion != null)
            {
                botMessage.Answer = state.PendingQuestion.Question;
            }

            await _agentStore.SaveAsync(botMessage.Id, botMessage.ChatId, state, ct);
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

    private async Task<StepResult> ExecuteStepWithLlmSafetyAsync(
        Step step,
        AgentExecutionState state,
        OrchestrationContext ctx,
        IAiProvider ai,
        CancellationToken ct)
    {
        if (string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase))
            return new StepResult(step.Id, "Answer", ExtractAnswerText(step.Args), null);

        if (string.Equals(step.Type, "Explain", StringComparison.OrdinalIgnoreCase))
        {
            var sourceId = step.Args.GetProperty("sourceStepId").GetString() ?? throw new Exception("sourceStepId is required");
            if (!state.StepResults.TryGetValue(sourceId, out var source))
                throw new Exception($"source step '{sourceId}' not found");
            var safe = JsonSerializer.Serialize(new { source.StepType, source.Metrics, source.LlmPayload });
            var text = await ai.GenerateAnswerAsync("Кратко объясни результат по безопасному payload: " + safe, ct);
            return new StepResult(step.Id, "Explain", text, null);
        }

        if (string.Equals(step.Type, "Summarize", StringComparison.OrdinalIgnoreCase))
        {
            var use = step.Args.TryGetProperty("use", out var arr)
                ? arr.EnumerateArray().Select(x => x.GetString()!).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray()
                : state.StepResults.Keys.ToArray();

            var payload = use.Where(id => state.StepResults.ContainsKey(id)).Select(id =>
            {
                var r = state.StepResults[id];
                return new { r.StepId, r.StepType, r.TextSummary, r.Metrics, r.LlmPayload };
            });

            var text = await ai.GenerateAnswerAsync("Собери финальный ответ только по безопасным данным: " + JsonSerializer.Serialize(payload), ct);
            return new StepResult(step.Id, "Summarize", text, null);
        }

        var handler = _handlers.FirstOrDefault(h => string.Equals(h.Type, step.Type, StringComparison.OrdinalIgnoreCase))
                      ?? throw new Exception($"No handler for type {step.Type}");

        return await handler.HandleAsync(step, ctx, ct);
    }

    private AgentExecutionState BuildInitialAgentState(Message userMessage, Message botMessage, List<Step> steps)
    {
        var now = DateTime.UtcNow;
        var planId = Guid.NewGuid().ToString("N");
        var order = steps.Select(s => s.Id).ToList();

        var state = new AgentExecutionState
        {
            Goal = new AgentGoal(Guid.NewGuid().ToString("N"), userMessage.ChatId, botMessage.Id, userMessage.Question ?? string.Empty,
                (userMessage.Question ?? string.Empty).Trim(), now, "system"),
            DoneCriteria = new List<AgentDoneCriteria>
            {
                new("has_sql", DoneCriteriaType.HasSqlResult, null, false, DoneCriteriaStatus.Pending, null, Array.Empty<string>()),
                new("has_explanation", DoneCriteriaType.HasExplanation, null, false, DoneCriteriaStatus.Pending, null, Array.Empty<string>()),
                new("has_summary", DoneCriteriaType.HasFinalSummary, null, true, DoneCriteriaStatus.Pending, null, Array.Empty<string>()),
                new("answered", DoneCriteriaType.AnsweredUserQuestion, null, true, DoneCriteriaStatus.Pending, null, Array.Empty<string>())
            },
            Plan = new AgentPlan(planId, 1, AgentPlanStatus.Active, now, now, order, order.FirstOrDefault()),
            UpdatedAtUtc = now
        };

        foreach (var step in steps)
        {
            state.Steps[step.Id] = new AgentPlanStep(step.Id, step.Type, step.Args, null, Array.Empty<string>(),
                AgentPlanStepStatus.Pending, 0, null, null, null);
        }

        return state;
    }

    private static List<AgentDoneCriteria> EvaluateDoneCriteria(
        IEnumerable<AgentDoneCriteria> criteria,
        IReadOnlyDictionary<string, AgentLoopStepResult> results)
    {
        var hasSql = results.Values.Any(r => string.Equals(r.StepType, "ExecuteSql", StringComparison.OrdinalIgnoreCase) && r.Status == AgentStepResultStatus.Success);
        var hasExplain = results.Values.Any(r => string.Equals(r.StepType, "Explain", StringComparison.OrdinalIgnoreCase) && r.Status == AgentStepResultStatus.Success);
        var hasSummary = results.Values.Any(r => string.Equals(r.StepType, "Summarize", StringComparison.OrdinalIgnoreCase) && r.Status == AgentStepResultStatus.Success);
        var hasAnswer = results.Values.Any(r => !string.IsNullOrWhiteSpace(r.TextSummary));

        return criteria.Select(c =>
        {
            var status = c.Type switch
            {
                DoneCriteriaType.HasSqlResult => hasSql ? DoneCriteriaStatus.Satisfied : DoneCriteriaStatus.Pending,
                DoneCriteriaType.HasExplanation => hasExplain ? DoneCriteriaStatus.Satisfied : DoneCriteriaStatus.Pending,
                DoneCriteriaType.HasFinalSummary => hasSummary ? DoneCriteriaStatus.Satisfied : DoneCriteriaStatus.Pending,
                DoneCriteriaType.AnsweredUserQuestion => hasAnswer ? DoneCriteriaStatus.Satisfied : DoneCriteriaStatus.Pending,
                _ => c.Status
            };
            return c with { Status = status, EvaluatedAtUtc = DateTime.UtcNow };
        }).ToList();
    }

    private AgentLoopStepResult BuildAgentStepResult(Step step, StepResult result, long projectId, long databaseId)
    {
        var qualityFlags = new List<string>();
        object? metrics = null;
        object? llmPayload = null;
        object? auditRef = null;

        if (string.Equals(result.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase) && result.Data is string tableJson)
        {
            var safe = _llmSafeTablePayloadBuilder.Build(tableJson, 120);
            if (safe.Truncated)
                qualityFlags.Add("TRUNCATED");
            if (safe.RowCount > LlmSafeTablePayloadBuilder.AutoSummaryThreshold)
                qualityFlags.Add("AUTO_SUMMARY_APPLIED");

            metrics = new { safe.RowCount, safe.Truncated, previewRows = safe.PreviewRows.Count };
            llmPayload = new
            {
                kind = "table",
                summaryTables = new[]
                {
                    new
                    {
                        safe.Columns,
                        previewRows = safe.PreviewRows,
                        previewRowsLimit = safe.PreviewRowsLimit,
                        safe.RowCount,
                        safe.Truncated,
                        aggregateSummary = safe.AggregateSummary,
                        samplingManifest = safe.SamplingManifest
                    }
                }
            };
            auditRef = new { projectId, databaseId, stepId = step.Id };
        }

        if (string.IsNullOrWhiteSpace(result.Text) && result.Data == null)
            qualityFlags.Add("EMPTY_RESULT");

        return new AgentLoopStepResult(
            step.Id,
            step.Type,
            AgentStepResultStatus.Success,
            result.Text,
            metrics,
            qualityFlags,
            llmPayload,
            auditRef,
            DateTime.UtcNow);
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

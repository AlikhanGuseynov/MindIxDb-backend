using System.Text.Json;
using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using MindixDb.Application.Agents;
using MindixDb.Application.DTOs;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Agents;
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
    private readonly ControllerV1 _controllerV1;
    private readonly ControllerV2 _controllerV2;
    private readonly ILogger<ChatMessageProcessor> _logger;
    private readonly AppDbContext _db;
    private readonly IEnumerable<IActionHandler> _handlers;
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
        LangfuseTracing tracing,
        ControllerV1 controllerV1,
        ControllerV2 controllerV2,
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
        _controllerV1 = controllerV1;
        _controllerV2 = controllerV2;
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

            var resumed = await TryResumeAskUserAsync(userMessage, text);
            if (resumed != null)
                return resumed;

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

    /// <summary>
    /// Генерирует ответ бота на сообщение пользователя.
    /// Основной метод оркестрации: AI создаёт план шагов, затем каждый шаг выполняется последовательно.
    /// </summary>
    private async Task<Message> GenerateBotReplyAsync(Message userMessage)
    {
        // ═══════════════════════════════════════════════════════════════════════════════════════
        // ШАГ 1: СОЗДАНИЕ СООБЩЕНИЯ-КОНТЕЙНЕРА БОТА
        // ═══════════════════════════════════════════════════════════════════════════════════════
        // Создаём пустое сообщение бота со статусом "Answering" (отвечаю).
        // Это сообщение будет контейнером для всех частей ответа (таблицы, графики, текст).
        // Сразу отправляем клиенту, чтобы UI показал индикатор загрузки.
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
        await SendToClientsAsync(botMessage.ChatId, botMessage);  // SignalR: "newMessage" - UI показывает спиннер

        try
        {
            // ═══════════════════════════════════════════════════════════════════════════════════
            // ШАГ 2: ПОДГОТОВКА КОНТЕКСТА ДЛЯ AI
            // ═══════════════════════════════════════════════════════════════════════════════════
            // Получаем AI-провайдер и собираем всю информацию, нужную для генерации плана:
            // - схема базы данных (таблицы, колонки, типы)
            // - история чата (summary предыдущих сообщений)
            // - правила безопасности (только SELECT, всегда LIMIT)
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var (projectId, databaseId) = await GetChatContextAsync(userMessage.ChatId);
            await AddChatContextTagsAsync(projectId, databaseId);  // Добавляем теги для трейсинга (Langfuse)

            // Собираем промпт из частей: вступление + схема БД + правила + история чата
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

            // ═══════════════════════════════════════════════════════════════════════════════════
            // ШАГ 3: AI ГЕНЕРИРУЕТ ПЛАН ВЫПОЛНЕНИЯ
            // ═══════════════════════════════════════════════════════════════════════════════════
            // AI возвращает JSON с массивом шагов (steps), например:
            // { "steps": [
            //     { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT..." } },
            //     { "id": "s2", "type": "BuildChart", "args": { "sourceStepId": "s1", "chartType": "bar" } },
            //     { "id": "s3", "type": "Answer", "args": { "text": "Вот результаты..." } }
            // ]}
            var raw = await ai.GenerateAnswerAsync(prompt);
            botMessage.AiAnswer = raw;  // Сохраняем сырой ответ AI для отладки и истории

            // Парсим JSON и валидируем структуру
            using var doc = JsonDocument.Parse(raw);

            if (!doc.RootElement.TryGetProperty("steps", out var stepsEl) ||
                stepsEl.ValueKind != JsonValueKind.Array)
            {
                throw new Exception("AI orchestration JSON missing 'steps' array.");
            }

            // ═══════════════════════════════════════════════════════════════════════════════════
            // ШАГ 4: СОЗДАНИЕ КОНТЕКСТА ОРКЕСТРАЦИИ
            // ═══════════════════════════════════════════════════════════════════════════════════
            // OrchestrationContext - это "память" между шагами. Каждый шаг может:
            // - читать результаты предыдущих шагов (ctx.Results["s1"])
            // - использовать projectId/databaseId для доступа к нужной БД
            var ctx = new OrchestrationContext
            {
                ProjectId = projectId,
                DatabaseId = databaseId,
                UserId = userMessage.SenderId
            };

            // Преобразуем JSON-шаги в типизированные объекты Step(id, type, args)
            var steps = stepsEl.EnumerateArray()
                .Select(e => new Step(
                    e.GetProperty("id").GetString()!,
                    e.GetProperty("type").GetString()!,
                    e.GetProperty("args")
                ))
                .ToList();

            // ═══════════════════════════════════════════════════════════════════════════════════
            // ШАГ 5: ИНИЦИАЛИЗАЦИЯ СИСТЕМЫ КОНТРОЛЯ ВЫПОЛНЕНИЯ
            // ═══════════════════════════════════════════════════════════════════════════════════
            // Controller - это "мозг" оркестрации, который после каждого шага решает:
            // - Continue: продолжить выполнение следующего шага
            // - Replan: изменить план (добавить/удалить шаги)
            // - AskUser: остановиться и задать уточняющий вопрос пользователю
            // - Stop: завершить выполнение
            var goal = BuildGoal(userMessage.Question);           // Цель: "Ответить на вопрос пользователя"
            var doneCriteria = BuildDoneCriteria();               // Критерии завершения
            var plan = BuildPlan(steps);                          // План с отслеживанием статуса каждого шага
            var planHistory = new PlanHistory();                  // История изменений плана (для replanning)
            var stepResults = new List<StepResultV2>();           // Результаты всех выполненных шагов
            var replanCount = 0;                                  // Счётчик перепланирований (макс. 2)
            ControllerDecision? lastDecision = null;              // Последнее решение контроллера
            string? askUserText = null;                           // Текст вопроса, если нужно уточнение

            // ═══════════════════════════════════════════════════════════════════════════════════
            // ШАГ 6: ЦИКЛ ВЫПОЛНЕНИЯ ШАГОВ
            // ═══════════════════════════════════════════════════════════════════════════════════
            // Последовательно выполняем каждый шаг из плана.
            // После каждого шага Controller решает, что делать дальше.
            for (var index = 0; index < steps.Count; index++)
            {
                var step = steps[index];

                // --- 6.1: ОБНОВЛЕНИЕ СТАТУСА ---
                // Отправляем клиенту статус "running:ExecuteSql" и т.д.
                await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} started");
                var planStep = FindPlanStep(plan, step.Id);
                if (planStep is not null)
                    planStep.Status = PlanStepStatus.InProgress;

                // --- 6.2: ПРОВЕРКА ПРОПУСКА ---
                // Шаг мог быть помечен как Skipped при replanning
                if (planStep?.Status == PlanStepStatus.Skipped)
                    continue;

                // --- 6.3: ПРОВЕРКА PLACEHOLDER-ШАГА ---
                // При replanning создаются placeholder-шаги для ExecuteSql без SQL-кода.
                // Такие шаги нельзя выполнить - нужен новый запрос к AI.
                if (IsReplanPlaceholderStep(step))
                {
                    if (planStep is not null)
                        planStep.Status = PlanStepStatus.Skipped;

                    await AddAndEmitPartAsync(
                        botMessage.ChatId,
                        botMessage.Id,
                        "Error",
                        JsonSerializer.Serialize(new
                        {
                            stepId = step.Id,
                            message = "Replan placeholder step cannot be executed without SQL."
                        })
                    );

                    continue;
                }

                // ═══════════════════════════════════════════════════════════════════════════════
                // ВЕТКА A: ОБРАБОТКА ШАГА ТИПА "Answer"
                // ═══════════════════════════════════════════════════════════════════════════════
                // Answer - это готовый текстовый ответ от AI (не требует вызова LLM).
                // AI уже сгенерировал текст при создании плана, просто показываем его.
                if (string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase))
                {
                    // --- A.1: Сохраняем начало выполнения шага в БД ---
                    var persisted = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                    // --- A.2: Извлекаем текст ответа из args ---
                    // Поддерживаем оба варианта: args.text или args.question
                    var answerText = ExtractAnswerText(step.Args);

                    // --- A.3: Создаём результат шага ---
                    var result = new StepResult(
                        StepId: step.Id,
                        Type: "Answer",
                        Text: answerText,
                        Data: null
                    );

                    // --- A.4: Сохраняем результат в контекст (для последующих шагов) ---
                    ctx.Results[step.Id] = result;

                    // --- A.5: Сохраняем результат в БД ---
                    var v2 = StepResultAdapter.FromStepResult(result, null);
                    stepResults.Add(v2);
                    await PersistStepFinishAsync(persisted, "Success", v2, null);

                    // --- A.6: Отправляем текст клиенту через SignalR ---
                    await EmitResultAsMessagePartAsync(
                        botMessage,
                        step,
                        result,
                        userMessage.Question,
                        projectId,
                        databaseId
                    );

                    if (planStep is not null)
                        planStep.Status = PlanStepStatus.Done;

                    // --- A.7: Контроллер решает, что делать дальше ---
                    (lastDecision, askUserText) = await EvaluateControllerDecisionAsync(
                        botMessage,
                        goal,
                        doneCriteria,
                        plan,
                        planHistory,
                        step,
                        v2,
                        replanCount);

                    // --- A.8: Уведомляем клиента о завершении шага ---
                    await _hub.Clients.Group("chat_" + botMessage.ChatId)
                        .SendAsync("stepCompleted", new
                        {
                            messageId = botMessage.Id,
                            stepId = step.Id,
                            type = step.Type,
                            status = "Success"
                        });

                    // --- A.9: Обработка решения Replan ---
                    // Контроллер может решить изменить план (добавить шаги, изменить порядок)
                    if (lastDecision.Decision == ControllerDecisionType.Replan)
                    {
                        replanCount++;
                        var replanResult = await ApplyReplanAsync(
                            botMessage,
                            plan,
                            planHistory,
                            steps,
                            step,
                            index,
                            v2,
                            lastDecision);

                        if (!string.IsNullOrWhiteSpace(replanResult.Error))
                        {
                            await AddAndEmitPartAsync(
                                botMessage.ChatId,
                                botMessage.Id,
                                "Error",
                                JsonSerializer.Serialize(new { stepId = step.Id, message = replanResult.Error })
                            );
                            break;
                        }

                        // Обновляем план и список шагов после replanning
                        plan = replanResult.Plan;
                        steps = replanResult.Steps;
                        index = replanResult.CurrentIndex;
                    }

                    // --- A.10: Проверка на остановку ---
                    // AskUser: ждём ответа пользователя
                    // Stop: завершаем выполнение (лимит replanning или другая причина)
                    if (lastDecision.Decision is ControllerDecisionType.AskUser
                        or ControllerDecisionType.Stop)
                        break;

                    continue;
                }

                // ═══════════════════════════════════════════════════════════════════════════════
                // ВЕТКА B: ОБРАБОТКА ДРУГИХ ТИПОВ ШАГОВ (ExecuteSql, BuildChart, Explain и др.)
                // ═══════════════════════════════════════════════════════════════════════════════
                // Для этих шагов используем паттерн Strategy - каждый тип имеет свой Handler.

                // --- B.1: Находим подходящий обработчик ---
                // Handlers зарегистрированы через DI: ExecuteSqlHandler, BuildChartHandler и т.д.
                var handler = _handlers.FirstOrDefault(h =>
                                  string.Equals(h.Type, step.Type, StringComparison.OrdinalIgnoreCase))
                              ?? throw new Exception($"No handler for type {step.Type}");

                // --- B.2: Сохраняем начало выполнения шага ---
                var persistedStep = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);

                try
                {
                    // --- B.3: ВЫПОЛНЕНИЕ ШАГА ---
                    // Здесь происходит основная работа:
                    // - ExecuteSqlHandler: выполняет SQL-запрос к БД пользователя
                    // - BuildChartHandler: генерирует ECharts спецификацию из данных
                    // - ExplainHandler: AI объясняет результаты запроса
                    // - SummarizeHandler: AI суммирует несколько шагов
                    var result = await handler.HandleAsync(step, ctx, CancellationToken.None);
                    ctx.Results[step.Id] = result;

                    // --- B.4: Сохраняем результат ---
                    var v2 = StepResultAdapter.FromStepResult(result, null);
                    stepResults.Add(v2);
                    await PersistStepFinishAsync(persistedStep, "Success", v2, null);

                    // --- B.5: Отправляем результат клиенту ---
                    // В зависимости от типа: Table (таблица), Chart (график), Text (текст)
                    await EmitResultAsMessagePartAsync(
                        botMessage,
                        step,
                        result,
                        userMessage.Question,
                        projectId,
                        databaseId
                    );

                    if (planStep is not null)
                        planStep.Status = PlanStepStatus.Done;

                    // --- B.6: Контроллер решает, что делать дальше ---
                    (lastDecision, askUserText) = await EvaluateControllerDecisionAsync(
                        botMessage,
                        goal,
                        doneCriteria,
                        plan,
                        planHistory,
                        step,
                        v2,
                        replanCount);

                    // --- B.7: Уведомляем клиента о завершении шага ---
                    await _hub.Clients.Group("chat_" + botMessage.ChatId)
                        .SendAsync("stepCompleted", new
                        {
                            messageId = botMessage.Id,
                            stepId = step.Id,
                            type = step.Type,
                            status = "Success"
                        });

                    // --- B.8: Обработка решения Replan ---
                    if (lastDecision.Decision == ControllerDecisionType.Replan)
                    {
                        replanCount++;
                        var replanResult = await ApplyReplanAsync(
                            botMessage,
                            plan,
                            planHistory,
                            steps,
                            step,
                            index,
                            v2,
                            lastDecision);

                        if (!string.IsNullOrWhiteSpace(replanResult.Error))
                        {
                            await AddAndEmitPartAsync(
                                botMessage.ChatId,
                                botMessage.Id,
                                "Error",
                                JsonSerializer.Serialize(new { stepId = step.Id, message = replanResult.Error })
                            );
                            break;
                        }

                        plan = replanResult.Plan;
                        steps = replanResult.Steps;
                        index = replanResult.CurrentIndex;
                    }

                    // --- B.9: Проверка на остановку ---
                    if (lastDecision.Decision is ControllerDecisionType.AskUser
                        or ControllerDecisionType.Stop)
                        break;
                }
                catch (Exception ex)
                {
                    // ═══════════════════════════════════════════════════════════════════════════
                    // ОБРАБОТКА ОШИБКИ ШАГА
                    // ═══════════════════════════════════════════════════════════════════════════
                    // Если шаг упал (неверный SQL, ошибка сети и т.д.):
                    // 1. Сохраняем ошибку в БД
                    // 2. Отправляем ошибку клиенту
                    // 3. Даём контроллеру возможность решить (может попробовать replan)
                    // 4. Прерываем выполнение
                    var v2 = StepResultAdapter.FromStepResult(null, ex);
                    stepResults.Add(v2);
                    await PersistStepFinishAsync(persistedStep, "Failed", v2, ex.Message);

                    if (planStep is not null)
                        planStep.Status = PlanStepStatus.Failed;

                    await AddAndEmitPartAsync(
                        botMessage.ChatId,
                        botMessage.Id,
                        "Error",
                        JsonSerializer.Serialize(new { stepId = step.Id, message = ex.Message })
                    );

                    _ = await EvaluateControllerDecisionAsync(
                        botMessage,
                        goal,
                        doneCriteria,
                        plan,
                        planHistory,
                        step,
                        v2,
                        replanCount);

                    throw;  // Пробрасываем ошибку выше
                }
            }
            // ═══════════════════════════════════════════════════════════════════════════════════
            // КОНЕЦ ЦИКЛА ВЫПОЛНЕНИЯ ШАГОВ
            // ═══════════════════════════════════════════════════════════════════════════════════

            // ═══════════════════════════════════════════════════════════════════════════════════
            // ШАГ 7: ФИНАЛИЗАЦИЯ ОТВЕТА
            // ═══════════════════════════════════════════════════════════════════════════════════
            botMessage.Status = MessageStatus.Success;

            // --- 7.1: Final Check (проверка завершённости) ---
            // Если мы не ждём ответа пользователя, проверяем, достигнуты ли все критерии.
            if (lastDecision?.Decision != ControllerDecisionType.AskUser)
            {
                var finalCheck = FinalCheckEvaluator.Evaluate(goal, doneCriteria, plan, planHistory, stepResults);
                var finalAnswer = BuildFinalAnswer(finalCheck);
                botMessage.AiAnswer = ControllerDecisionStore.UpdateFinalCheck(
                    botMessage.AiAnswer,
                    plan,
                    planHistory,
                    finalCheck,
                    AgentState.Completed);

                // Добавляем финальное сообщение о статусе выполнения
                if (!string.IsNullOrWhiteSpace(finalAnswer))
                {
                    botMessage.Answer = finalAnswer;
                    await AddAndEmitPartAsync(
                        botMessage.ChatId,
                        botMessage.Id,
                        "Text",
                        JsonSerializer.Serialize(new { stepId = "final", text = finalAnswer })
                    );
                }
            }

            // --- 7.2: Если ждём ответа пользователя ---
            if (lastDecision?.Decision == ControllerDecisionType.AskUser && !string.IsNullOrWhiteSpace(askUserText))
                botMessage.Answer = askUserText;

            // --- 7.3: Формирование итогового Answer ---
            // Приоритет: Summarize > последний текстовый результат > "Готово."
            // Это текст, который показывается в превью сообщения.
            if (string.IsNullOrWhiteSpace(botMessage.Answer))
            {
                botMessage.Answer =
                    ctx.Results.Values
                        .LastOrDefault(r => string.Equals(r.Type, "Summarize", StringComparison.OrdinalIgnoreCase))?.Text
                    ?? ctx.Results.Values.LastOrDefault(r => !string.IsNullOrWhiteSpace(r.Text))?.Text
                    ?? "Готово.";
            }
        }
        catch (Exception ex)
        {
            // ═══════════════════════════════════════════════════════════════════════════════════
            // ГЛОБАЛЬНАЯ ОБРАБОТКА ОШИБОК
            // ═══════════════════════════════════════════════════════════════════════════════════
            // Если что-то пошло не так на любом этапе, помечаем сообщение как Failed
            botMessage.Status = MessageStatus.Failed;
            botMessage.ErrorMessage = ex.Message;
        }

        // ═══════════════════════════════════════════════════════════════════════════════════════
        // ШАГ 8: СОХРАНЕНИЕ И ОТПРАВКА ФИНАЛЬНОГО СОСТОЯНИЯ
        // ═══════════════════════════════════════════════════════════════════════════════════════
        await _db.SaveChangesAsync();
        await UpdateMessage(botMessage);  // SignalR: "updateMessage" - UI обновляет сообщение
        return botMessage;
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

    private async Task<Message?> TryResumeAskUserAsync(Message userMessage, string userAnswer)
    {
        var botMessage = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ChatId == userMessage.ChatId && m.SenderId == _botUserId)
            .OrderByDescending(m => m.CreatedAt)
            .FirstOrDefaultAsync();

        if (botMessage == null)
            return null;

        var envelope = ControllerDecisionStore.TryGetEnvelope(botMessage.AiAnswer);
        if (envelope == null || envelope.State != AgentState.WaitingForUser || envelope.AskUserQuestion == null)
            return null;

        var plan = envelope.Plan ?? new Plan();
        var planHistory = envelope.PlanHistory ?? new PlanHistory();
        var cycles = envelope.AskUserCycles;

        if (cycles >= 2)
        {
            var stopDecision = new ControllerDecision
            {
                Decision = ControllerDecisionType.Stop,
                Reason = "ask_user_limit",
                TriggerStepId = envelope.AskUserQuestion.RelatedStepId
            };

            var updatedAiAnswer = ControllerDecisionStore.AppendDecision(
                botMessage.AiAnswer,
                plan,
                planHistory,
                stopDecision);
            var finalCheck = FinalCheckEvaluator.Evaluate(BuildGoal(userMessage.Question), BuildDoneCriteria(), plan, planHistory, new List<StepResultV2>());
            updatedAiAnswer = ControllerDecisionStore.UpdateFinalCheck(
                updatedAiAnswer,
                plan,
                planHistory,
                finalCheck,
                AgentState.Completed);

            var finalAnswer = BuildFinalAnswer(finalCheck);
            await UpdateBotMessageAsync(botMessage.Id, updatedAiAnswer, finalAnswer);
            if (!string.IsNullOrWhiteSpace(finalAnswer))
            {
                await AddAndEmitPartAsync(
                    botMessage.ChatId,
                    botMessage.Id,
                    "Text",
                    JsonSerializer.Serialize(new { stepId = "final", text = finalAnswer })
                );
            }
            await AddAndEmitPartAsync(
                botMessage.ChatId,
                botMessage.Id,
                "Error",
                JsonSerializer.Serialize(new { stepId = envelope.AskUserQuestion.RelatedStepId, message = "ask_user_limit" })
            );

            return await ReloadBotMessageAsync(botMessage.Id);
        }

        var resolution = AskUserAnswerResolver.Resolve(envelope.AskUserQuestion, userAnswer, plan);
        if (resolution.FollowUpQuestion != null)
        {
            var followUpCycles = cycles + 1;
            var updated = ControllerDecisionStore.UpdateAskUserState(
                botMessage.AiAnswer,
                plan,
                planHistory,
                AgentState.WaitingForUser,
                resolution.FollowUpQuestion,
                followUpCycles);

            await UpdateBotMessageAsync(botMessage.Id, updated, botMessage.Answer);

            await AddAndEmitPartAsync(
                botMessage.ChatId,
                botMessage.Id,
                "Text",
                JsonSerializer.Serialize(new { stepId = resolution.FollowUpQuestion.RelatedStepId, text = resolution.FollowUpQuestion.Text })
            );

            return await ReloadBotMessageAsync(botMessage.Id);
        }

        foreach (var op in resolution.Ops)
        {
            planHistory.Ops.Add(op);
            var mutation = PlanMutator.Apply(plan, op);
            if (mutation.Error != null || mutation.UpdatedPlan == null)
            {
                await AddAndEmitPartAsync(
                    botMessage.ChatId,
                    botMessage.Id,
                    "Error",
                    JsonSerializer.Serialize(new { stepId = envelope.AskUserQuestion.RelatedStepId, message = mutation.Error ?? "plan_mutation_failed" })
                );
                return await ReloadBotMessageAsync(botMessage.Id);
            }

            plan = mutation.UpdatedPlan;
        }

        var resumedAiAnswer = ControllerDecisionStore.UpdateAskUserState(
            botMessage.AiAnswer,
            plan,
            planHistory,
            AgentState.Resumed,
            null,
            cycles + 1);
        await UpdateBotMessageAsync(botMessage.Id, resumedAiAnswer, botMessage.Answer);

        var stepArgsMap = await _db.MessageSteps
            .AsNoTracking()
            .Where(s => s.MessageId == botMessage.Id)
            .ToDictionaryAsync(s => s.StepId, s => s.ArgsJson);

        var existingSteps = new Dictionary<string, Step>(StringComparer.OrdinalIgnoreCase);
        foreach (var planStep in plan.Steps)
        {
            if (stepArgsMap.TryGetValue(planStep.StepId, out var argsJson) && !string.IsNullOrWhiteSpace(argsJson))
            {
                using var doc = JsonDocument.Parse(argsJson);
                existingSteps[planStep.StepId] = new Step(planStep.StepId, planStep.Type, doc.RootElement.Clone());
            }
        }

        var steps = BuildExecutionSteps(plan, existingSteps, envelope.AskUserQuestion.RelatedStepId);
        var startIndex = steps.FindIndex(step => string.Equals(step.Id, envelope.AskUserQuestion.RelatedStepId, StringComparison.OrdinalIgnoreCase));
        if (startIndex < 0)
            startIndex = 0;

        await ContinueExecutionAsync(botMessage.Id, userMessage, plan, planHistory, steps, startIndex);
        return await ReloadBotMessageAsync(botMessage.Id);
    }

    private async Task ContinueExecutionAsync(
        Guid botMessageId,
        Message userMessage,
        Plan plan,
        PlanHistory planHistory,
        List<Step> steps,
        int startIndex)
    {
        var botMessage = await _db.Messages.FirstAsync(m => m.Id == botMessageId);
        var (projectId, databaseId) = await GetChatContextAsync(userMessage.ChatId);
        var stepResults = new List<StepResultV2>();

        var ctx = new OrchestrationContext
        {
            ProjectId = projectId,
            DatabaseId = databaseId,
            UserId = userMessage.SenderId
        };

        for (var index = startIndex; index < steps.Count; index++)
        {
            var step = steps[index];
            var planStep = FindPlanStep(plan, step.Id);
            if (planStep?.Status == PlanStepStatus.Skipped)
                continue;

            await UpdateStatus(botMessage.Id, $"running:{step.Type}", $"step {step.Id} started");

            if (IsReplanPlaceholderStep(step))
            {
                if (planStep is not null)
                    planStep.Status = PlanStepStatus.Skipped;

                await AddAndEmitPartAsync(
                    botMessage.ChatId,
                    botMessage.Id,
                    "Error",
                    JsonSerializer.Serialize(new { stepId = step.Id, message = "Replan placeholder step cannot be executed without SQL." })
                );

                continue;
            }

            if (string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase))
            {
                var persisted = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);
                var answerText = ExtractAnswerText(step.Args);
                var result = new StepResult(step.Id, "Answer", answerText);
                ctx.Results[step.Id] = result;
                var v2 = StepResultAdapter.FromStepResult(result, null);
                stepResults.Add(v2);
                await PersistStepFinishAsync(persisted, "Success", v2, null);
                await EmitResultAsMessagePartAsync(botMessage, step, result, userMessage.Question, projectId, databaseId);
                if (planStep is not null)
                    planStep.Status = PlanStepStatus.Done;
                continue;
            }

            var handler = _handlers.FirstOrDefault(h => string.Equals(h.Type, step.Type, StringComparison.OrdinalIgnoreCase))
                          ?? throw new Exception($"No handler for type {step.Type}");

            var persistedStep = await PersistStepStartAsync(botMessage.ChatId, botMessage.Id, step, DateTime.UtcNow);
            try
            {
                var result = await handler.HandleAsync(step, ctx, CancellationToken.None);
                ctx.Results[step.Id] = result;
                var v2 = StepResultAdapter.FromStepResult(result, null);
                stepResults.Add(v2);
                await PersistStepFinishAsync(persistedStep, "Success", v2, null);
                await EmitResultAsMessagePartAsync(botMessage, step, result, userMessage.Question, projectId, databaseId);
                if (planStep is not null)
                    planStep.Status = PlanStepStatus.Done;
            }
            catch (Exception ex)
            {
                var v2 = StepResultAdapter.FromStepResult(null, ex);
                stepResults.Add(v2);
                await PersistStepFinishAsync(persistedStep, "Failed", v2, ex.Message);
                if (planStep is not null)
                    planStep.Status = PlanStepStatus.Failed;
                await AddAndEmitPartAsync(
                    botMessage.ChatId,
                    botMessage.Id,
                    "Error",
                    JsonSerializer.Serialize(new { stepId = step.Id, message = ex.Message })
                );
                break;
            }
        }

        botMessage.Status = MessageStatus.Success;
        var finalCheck = FinalCheckEvaluator.Evaluate(BuildGoal(userMessage.Question), BuildDoneCriteria(), plan, planHistory, stepResults);
        var finalAnswer = BuildFinalAnswer(finalCheck);
        botMessage.AiAnswer = ControllerDecisionStore.UpdateFinalCheck(
            botMessage.AiAnswer,
            plan,
            planHistory,
            finalCheck,
            AgentState.Completed);
        if (!string.IsNullOrWhiteSpace(finalAnswer))
        {
            botMessage.Answer = finalAnswer;
            await AddAndEmitPartAsync(
                botMessage.ChatId,
                botMessage.Id,
                "Text",
                JsonSerializer.Serialize(new { stepId = "final", text = finalAnswer })
            );
        }
        await _db.SaveChangesAsync();
        await UpdateMessage(botMessage);
    }

    private async Task UpdateBotMessageAsync(Guid messageId, string aiAnswer, string? answer)
    {
        var botMessage = await _db.Messages.FirstAsync(m => m.Id == messageId);
        botMessage.AiAnswer = aiAnswer;
        if (!string.IsNullOrWhiteSpace(answer))
            botMessage.Answer = answer;
        await _db.SaveChangesAsync();
        await UpdateMessage(botMessage);
    }

    private async Task<Message> ReloadBotMessageAsync(Guid messageId)
    {
        return await _db.Messages
            .Include(m => m.Parts)
            .FirstAsync(m => m.Id == messageId);
    }

    private sealed class ReplanApplyResult
    {
        public Plan Plan { get; init; } = new();
        public List<Step> Steps { get; init; } = new();
        public int CurrentIndex { get; init; }
        public string? Error { get; init; }
    }

    private async Task<ReplanApplyResult> ApplyReplanAsync(
        Message botMessage,
        Plan plan,
        PlanHistory planHistory,
        List<Step> steps,
        Step currentStep,
        int currentIndex,
        StepResultV2 lastResult,
        ControllerDecision decision)
    {
        var ops = decision.ReplanOps != null && decision.ReplanOps.Count > 0
            ? decision.ReplanOps
            : ReplanStrategyV1.BuildOps(decision, lastResult, plan);
        if (ops.Count == 0)
        {
            return new ReplanApplyResult
            {
                Plan = plan,
                Steps = steps,
                CurrentIndex = currentIndex
            };
        }

        foreach (var op in ops)
        {
            planHistory.Ops.Add(op);
            var mutation = PlanMutator.Apply(plan, op);
            if (mutation.Error != null || mutation.UpdatedPlan == null)
            {
                return new ReplanApplyResult
                {
                    Plan = plan,
                    Steps = steps,
                    CurrentIndex = currentIndex,
                    Error = mutation.Error ?? "Plan mutation failed."
                };
            }

            plan = mutation.UpdatedPlan;
        }

        var stepMap = steps.ToDictionary(step => step.Id, StringComparer.OrdinalIgnoreCase);
        var updatedSteps = BuildExecutionSteps(plan, stepMap, decision.TriggerStepId);
        var newIndex = updatedSteps.FindIndex(step => string.Equals(step.Id, currentStep.Id, StringComparison.OrdinalIgnoreCase));
        if (newIndex < 0)
            newIndex = currentIndex;

        botMessage.AiAnswer = ControllerDecisionStore.UpdatePlanSnapshot(
            botMessage.AiAnswer,
            plan,
            planHistory);

        return new ReplanApplyResult
        {
            Plan = plan,
            Steps = updatedSteps,
            CurrentIndex = newIndex
        };
    }

    private static List<Step> BuildExecutionSteps(
        Plan plan,
        IReadOnlyDictionary<string, Step> existingSteps,
        string? triggerStepId)
    {
        var steps = new List<Step>();

        foreach (var planStep in plan.Steps)
        {
            if (existingSteps.TryGetValue(planStep.StepId, out var existing))
            {
                steps.Add(existing);
                continue;
            }

            var args = BuildReplanArgs(planStep, triggerStepId);
            steps.Add(new Step(planStep.StepId, planStep.Type, args));
        }

        return steps;
    }

    private static JsonElement BuildReplanArgs(PlanStep planStep, string? triggerStepId)
    {
        if (string.Equals(planStep.Type, "Explain", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.SerializeToElement(new
            {
                sourceStepId = triggerStepId ?? planStep.DependsOn?.FirstOrDefault()
            });
        }

        if (string.Equals(planStep.Type, "Summarize", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.SerializeToElement(new
            {
                use = triggerStepId == null ? Array.Empty<string>() : new[] { triggerStepId }
            });
        }

        if (string.Equals(planStep.Type, "Answer", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.SerializeToElement(new
            {
                text = "Уточнение будет получено в следующем сообщении."
            });
        }

        if (string.Equals(planStep.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.SerializeToElement(new
            {
                replanPlaceholder = true
            });
        }

        return JsonSerializer.SerializeToElement(new { });
    }

    private static PlanStep? FindPlanStep(Plan plan, string stepId)
    {
        return plan.Steps.FirstOrDefault(step =>
            string.Equals(step.StepId, stepId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsReplanPlaceholderStep(Step step)
    {
        if (!string.Equals(step.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
            return false;

        if (step.Args.TryGetProperty("replanPlaceholder", out var placeholder)
            && placeholder.ValueKind == JsonValueKind.True)
            return true;

        if (!step.Args.TryGetProperty("sql", out var sqlEl))
            return true;

        return sqlEl.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(sqlEl.GetString());
    }

    private static ControllerDecision BuildReplanLimitDecision(string stepId)
    {
        return new ControllerDecision
        {
            Decision = ControllerDecisionType.Stop,
            Reason = "replanning_limit",
            TriggerStepId = stepId
        };
    }

    private string GetControllerMode()
    {
        var mode = _config.GetValue<string>("Chat:ControllerMode");
        return string.IsNullOrWhiteSpace(mode) ? "v1" : mode.Trim().ToLowerInvariant();
    }

    private IController ResolveController(string mode)
    {
        return mode switch
        {
            "v2" => _controllerV2,
            "auto" => _controllerV2,
            _ => _controllerV1
        };
    }

    private async Task<(ControllerDecision Decision, string? AskUserText)> EvaluateControllerDecisionAsync(
        Message botMessage,
        Goal goal,
        DoneCriteria doneCriteria,
        Plan plan,
        PlanHistory planHistory,
        Step step,
        StepResultV2 lastResult,
        int replanCount)
    {
        string? askUserText = null;
        var input = new ControllerInput
        {
            Goal = goal,
            DoneCriteria = doneCriteria,
            Plan = plan,
            PlanHistory = planHistory,
            LastStepResult = lastResult,
            RecentFindings = BuildRecentFindings(lastResult)
        };

        var controllerMode = GetControllerMode();
        Activity.Current?.SetTag("controller.mode", controllerMode);
        _logger.LogInformation("controller_mode={ControllerMode}", controllerMode);

        var controller = ResolveController(controllerMode);
        var decision = controller.Decide(input);
        if (controller is ControllerV1)
        {
            Activity.Current?.SetTag("controller.decision_source", "v1");
            Activity.Current?.SetTag("controller.decision", decision.Decision.ToString());
            _logger.LogInformation("decision_source=v1 decision={Decision}", decision.Decision);
        }
        if (decision.Decision == ControllerDecisionType.Replan && replanCount >= 2)
        {
            decision = BuildReplanLimitDecision(step.Id);
        }
        if (string.IsNullOrWhiteSpace(decision.TriggerStepId))
            decision.TriggerStepId = step.Id;

        botMessage.AiAnswer = ControllerDecisionStore.AppendDecision(
            botMessage.AiAnswer,
            plan,
            planHistory,
            decision);

        askUserText = null;
        if (decision.Decision == ControllerDecisionType.AskUser)
        {
            var envelope = ControllerDecisionStore.TryGetEnvelope(botMessage.AiAnswer);
            var cycles = envelope?.AskUserCycles ?? 0;
            if (cycles >= 2)
            {
                decision = BuildAskUserLimitDecision(step.Id);
                botMessage.AiAnswer = ControllerDecisionStore.AppendDecision(
                    botMessage.AiAnswer,
                    plan,
                    planHistory,
                    decision);
            }
            else
            {
                var question = EnsureAskUserQuestion(decision, step.Id);
                askUserText = question.Text;
                botMessage.AiAnswer = ControllerDecisionStore.UpdateAskUserState(
                    botMessage.AiAnswer,
                    plan,
                    planHistory,
                    AgentState.WaitingForUser,
                    question,
                    cycles + 1);

                var payloadJson = JsonSerializer.Serialize(new
                {
                    stepId = question.RelatedStepId,
                    text = askUserText
                });

                await AddAndEmitPartAsync(botMessage.ChatId, botMessage.Id, "Text", payloadJson);
                return (decision, askUserText);
            }
        }

        return (decision, askUserText);
    }

    private static Goal BuildGoal(string? question)
    {
        return new Goal
        {
            Text = string.IsNullOrWhiteSpace(question)
                ? "Ответить на вопрос пользователя."
                : question.Trim()
        };
    }

    private static DoneCriteria BuildDoneCriteria()
    {
        return new DoneCriteria
        {
            Items = new List<string>
            {
                "Ответить на вопрос пользователя",
                "Указать ключевые показатели при наличии данных",
                "Сообщить об ограничениях данных при необходимости"
            }
        };
    }

    private static Plan BuildPlan(IEnumerable<Step> steps)
    {
        return new Plan
        {
            Steps = steps.Select(step => new PlanStep
            {
                StepId = step.Id,
                Type = step.Type,
                Title = $"{step.Type} ({step.Id})",
                Intent = $"Execute {step.Type}",
                ExpectedOutput = GetExpectedOutput(step.Type),
                Status = PlanStepStatus.Pending
            }).ToList()
        };
    }

    private static string GetExpectedOutput(string type)
    {
        if (string.Equals(type, "ExecuteSql", StringComparison.OrdinalIgnoreCase))
            return "table";
        if (string.Equals(type, "BuildChart", StringComparison.OrdinalIgnoreCase))
            return "chart";
        return "text";
    }

    private static List<string> BuildRecentFindings(StepResultV2 result)
    {
        var findings = new List<string>();

        if (result.LlmPayload?.KeyFindings != null)
            findings.AddRange(result.LlmPayload.KeyFindings);

        var topValues = result.SummaryTables?.FirstOrDefault(
            table => string.Equals(table.Name, "topValues", StringComparison.OrdinalIgnoreCase));
        if (topValues != null)
        {
            foreach (var row in topValues.Rows.Take(3))
            {
                if (row.Length >= 3)
                    findings.Add($"{row[0]}: {row[1]} ({row[2]})");
            }
        }

        return findings;
    }

    private static string BuildAskUserText(ControllerDecision decision)
    {
        return $"Нужно уточнение: {decision.Reason}";
    }

    private static string BuildFinalAnswer(FinalCheck finalCheck)
    {
        return finalCheck.Status switch
        {
            FinalCheckStatus.Complete => "Задача выполнена. Критерии подтверждены.",
            FinalCheckStatus.Partial => "Задача выполнена частично. Некоторые критерии не подтверждены.",
            FinalCheckStatus.Blocked => "Задача заблокирована: недостаточно данных или возникли ошибки.",
            _ => "Готово."
        };
    }

    private static AskUserQuestion BuildAskUserQuestion(ControllerDecision decision, string stepId)
    {
        var reason = decision.Reason.Contains("ambiguous", StringComparison.OrdinalIgnoreCase)
            ? "ambiguous"
            : decision.Reason.Contains("missing", StringComparison.OrdinalIgnoreCase)
                ? "missing_data"
                : "clarification";

        return new AskUserQuestion
        {
            QuestionId = Guid.NewGuid().ToString(),
            Text = $"Уточните параметр для шага {stepId} (одно значение).",
            Reason = reason,
            RelatedStepId = stepId,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    private static AskUserQuestion EnsureAskUserQuestion(ControllerDecision decision, string stepId)
    {
        if (decision.AskUser != null && !string.IsNullOrWhiteSpace(decision.AskUser.Text))
        {
            if (string.IsNullOrWhiteSpace(decision.AskUser.QuestionId))
                decision.AskUser.QuestionId = Guid.NewGuid().ToString();
            if (string.IsNullOrWhiteSpace(decision.AskUser.RelatedStepId))
                decision.AskUser.RelatedStepId = stepId;
            if (decision.AskUser.CreatedAtUtc == default)
                decision.AskUser.CreatedAtUtc = DateTime.UtcNow;
            return decision.AskUser;
        }

        return BuildAskUserQuestion(decision, stepId);
    }

    private static ControllerDecision BuildAskUserLimitDecision(string stepId)
    {
        return new ControllerDecision
        {
            Decision = ControllerDecisionType.Stop,
            Reason = "ask_user_limit",
            TriggerStepId = stepId
        };
    }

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

    private async Task PersistStepFinishAsync(
        MessageStep ms,
        string status,
        StepResultV2 result,
        string? error)
    {
        ms.Status = status;
        ms.FinishedAt = DateTime.UtcNow;
        ms.OutputJson = JsonSerializer.Serialize(result, AgentJsonOptions.Default);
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

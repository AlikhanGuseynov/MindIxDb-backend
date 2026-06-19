using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Api.Extensions;
using MindIxDb.Application.Orchestration;
using MindIxDb.Domain.Entities;
using MindIxDb.Infrastructure.Observability;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Цель для live-прогона: реальная подключённая база и её владелец.
/// </summary>
public sealed record LiveTarget(
    long DatabaseId,
    long ProjectId,
    Guid OwnerId,
    string DatabaseName,
    string DatabaseType,
    int TableCount,
    string OwnerEmail,
    string ProjectName);

/// <summary>Один ход многоходового диалога: вопрос, ответ агента и статус.</summary>
public sealed record ConversationTurn(string Question, string? Answer, bool Success);

/// <summary>Результат проверки построения графика: ответ, число построенных chart-частей, статус.</summary>
public sealed record ChartProbeResult(string Question, string? Answer, int ChartParts, bool Success);

/// <summary>
/// Запуск агента на РЕАЛЬНОЙ базе пользователя через боевой конвейер.
/// В отличие от EvalHarness НИЧЕГО не подменяет: реальный Npgsql AppDbContext,
/// боевой PromptBuilder (реальная схема) и боевой SqlExecutor (SQL по целевой базе, только SELECT).
/// Агент запускается напрямую через оркестратор, чтобы метрики получили полный Investigation.
/// Каждый прогон создаёт служебный eval-чат + сообщение (нужно для FK трассы).
/// </summary>
public sealed class LiveEvalHarness : IDisposable
{
    private readonly ServiceProvider _root;
    private readonly AgentRuntimeOptions _runtimeOptions;

    public LiveEvalHarness(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default не задан — нужна строка подключения к базе приложения.");

        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging();
        services.AddHttpClient();
        services.AddSignalR();
        services.AddSingleton<IWebHostEnvironment>(new EvalHostEnvironment());
        services.AddOptions<LangfuseOptions>();
        services.AddSingleton<LangfuseTracing>();
        var langfuseExport = EvalTelemetry.AddLangfuseExport(services, configuration, "MindIxDb.Evals.Live");

        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

        services.AddApplicationServices();

        // Декоратор PromptBuilder: позволяет циклу улучшения подменять intro, схема остаётся реальной.
        services.AddScoped<PromptBuilder>();
        services.RemoveAll<IPromptBuilder>();
        services.AddScoped<IPromptBuilder, LivePromptBuilder>();
        services.AddScoped<LiveRunContext>();

        _root = services.BuildServiceProvider();

        // Без generic-хоста TracerProvider не стартует сам — форсируем, чтобы слушатель ActivitySource подключился.
        if (langfuseExport)
            _ = _root.GetService(typeof(OpenTelemetry.Trace.TracerProvider));

        _runtimeOptions = _root.GetRequiredService<
            Microsoft.Extensions.Options.IOptions<AgentRuntimeOptions>>().Value;
        _runtimeOptions.UseAgent = true;
        _runtimeOptions.EnableAutonomousAnalyst = true;
        _runtimeOptions.EnableAnalyticalMemory = false; // не засоряем БД памятью
    }

    /// <summary>Список реальных баз с количеством таблиц (метаданных схемы) — что доступно для теста.</summary>
    public async Task<IReadOnlyList<LiveTarget>> DiscoverAsync(CancellationToken ct = default)
    {
        await using var scope = _root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var targets = await db.Databases
            .AsNoTracking()
            .Select(d => new
            {
                d.Id,
                d.ProjectId,
                d.CreatedById,
                d.Name,
                d.Type,
                TableCount = d.Tables.Count,
                OwnerEmail = db.Users.Where(u => u.Id == d.CreatedById).Select(u => u.Email).FirstOrDefault(),
                ProjectName = db.Projects.Where(p => p.Id == d.ProjectId).Select(p => p.Name).FirstOrDefault()
            })
            .ToListAsync(ct);

        return targets
            .Select(t => new LiveTarget(
                t.Id, t.ProjectId, t.CreatedById, t.Name ?? "(no name)", t.Type.ToString(),
                t.TableCount, t.OwnerEmail ?? "(unknown)", t.ProjectName ?? "(no project)"))
            .OrderByDescending(t => t.TableCount)
            .ToList();
    }

    /// <summary>Оригинальный intro агента — стартовая точка цикла улучшения.</summary>
    public string GetBaselineIntro()
    {
        using var scope = _root.CreateScope();
        return scope.ServiceProvider.GetRequiredService<PromptBuilder>().BuildIntro();
    }

    /// <summary>Прогоняет один вопрос на реальной базе. Создаёт служебный eval-чат и сообщение.</summary>
    public async Task<AgentRunRecord> RunAsync(
        string question,
        LiveTarget target,
        CancellationToken ct = default)
        => await RunAsync(question, target, PromptVariant.Baseline, ct);

    /// <summary>Прогон с конкретным вариантом промпта (для цикла улучшения).</summary>
    public async Task<AgentRunRecord> RunAsync(
        string question,
        LiveTarget target,
        PromptVariant variant,
        CancellationToken ct = default)
    {
        await using var scope = _root.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<LiveRunContext>().Variant = variant;
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var chat = new Chat
        {
            ProjectId = target.ProjectId,
            OwnerId = target.OwnerId,
            DatabaseId = target.DatabaseId,
            Name = $"[EVAL] {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
            CreatedAt = DateTime.UtcNow
        };
        db.Chats.Add(chat);
        await db.SaveChangesAsync(ct);

        var message = new Message
        {
            Id = Guid.NewGuid(),
            ChatId = chat.Id,
            SenderId = target.OwnerId,
            Question = question,
            CreatedAt = DateTime.UtcNow,
            Status = MessageStatus.Answering
        };
        db.Messages.Add(message);
        await db.SaveChangesAsync(ct);

        var context = new AgentExecutionContext
        {
            ChatId = chat.Id,
            MessageId = message.Id,
            ProjectId = target.ProjectId,
            DatabaseId = target.DatabaseId,
            UserId = target.OwnerId,
            UserInput = question,
            DefaultRowLimit = 200
        };

        var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentOrchestrator>();

        // Стабильный id прогона = по вопросу (а не по chat.Id), чтобы анти-дрейф сравнение цикла работало.
        var scenarioId = StableId(question);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var outcome = await orchestrator.RunAsync(context, ct);
            stopwatch.Stop();
            return new AgentRunRecord
            {
                ScenarioId = scenarioId,
                VariantId = variant.Id,
                Outcome = outcome,
                Context = context,
                Duration = stopwatch.Elapsed
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return new AgentRunRecord
            {
                ScenarioId = scenarioId,
                VariantId = variant.Id,
                Outcome = new AgentRunOutcome(false, context.FinalAnswer, ex.Message),
                Context = context,
                Error = ex.ToString(),
                Duration = stopwatch.Elapsed
            };
        }
    }

    private static string StableId(string question)
    {
        var trimmed = question.Trim();
        var key = trimmed.Length <= 40 ? trimmed : trimmed[..40];
        return "live:" + key;
    }

    /// <summary>
    /// Многоходовой прогон в ОДНОМ чате через боевой ChatMessageProcessor — проверка внутрисессионной памяти.
    /// Каждый ход видит предыдущие (через chat summary). Возвращает вопрос/ответ по каждому ходу.
    /// </summary>
    public Task<IReadOnlyList<ConversationTurn>> RunConversationAsync(
        IReadOnlyList<string> turns,
        LiveTarget target,
        CancellationToken ct = default)
        => RunConversationAsync(turns, target, PromptVariant.Baseline, ct);

    public async Task<IReadOnlyList<ConversationTurn>> RunConversationAsync(
        IReadOnlyList<string> turns,
        LiveTarget target,
        PromptVariant variant,
        CancellationToken ct = default)
    {
        await using var scope = _root.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<LiveRunContext>().Variant = variant;
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<IChatMessageProcessor>();

        var chat = new Chat
        {
            ProjectId = target.ProjectId,
            OwnerId = target.OwnerId,
            DatabaseId = target.DatabaseId,
            Name = $"[EVAL-CONVO] {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
            CreatedAt = DateTime.UtcNow
        };
        db.Chats.Add(chat);
        await db.SaveChangesAsync(ct);

        var results = new List<ConversationTurn>();
        foreach (var question in turns)
        {
            var bot = await processor.HandleUserMessageAsync(chat.Id, target.OwnerId, question);
            results.Add(new ConversationTurn(question, bot.Answer, bot.Status == MessageStatus.Success));
        }
        return results;
    }

    /// <summary>
    /// Проверка построения графика: задаёт вопрос с явным запросом графика и считает,
    /// сколько частей типа "Chart" агент реально создал (через боевой ChatMessageProcessor).
    /// </summary>
    public async Task<ChartProbeResult> RunChartProbeAsync(string question, LiveTarget target, CancellationToken ct = default)
    {
        await using var scope = _root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<IChatMessageProcessor>();

        var chat = new Chat
        {
            ProjectId = target.ProjectId,
            OwnerId = target.OwnerId,
            DatabaseId = target.DatabaseId,
            Name = $"[EVAL-CHART] {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
            CreatedAt = DateTime.UtcNow
        };
        db.Chats.Add(chat);
        await db.SaveChangesAsync(ct);

        var bot = await processor.HandleUserMessageAsync(chat.Id, target.OwnerId, question);

        var chartParts = await db.MessageParts
            .AsNoTracking()
            .CountAsync(p => p.MessageId == bot.Id && p.Type == "Chart", ct);

        return new ChartProbeResult(question, bot.Answer, chartParts, bot.Status == MessageStatus.Success);
    }

    public async Task<string> GenerateWithModelAsync(AiModel model, string prompt, CancellationToken ct = default)
    {
        await using var scope = _root.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAiProviderFactory>().GetProvider(model);
        return await provider.GenerateAnswerAsync(prompt, ct);
    }

    public void Dispose() => _root.Dispose();
}

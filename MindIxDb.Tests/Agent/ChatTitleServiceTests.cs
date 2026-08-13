using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Services;

namespace MindIxDb.Tests.Agent;

/// <summary>
/// Название чата по первому вопросу.
///
/// Проверяется главное свойство: генерация не может ухудшить состояние чата.
/// Сорвавшаяся модель, пустой ответ или отключённая настройка оставляют то имя,
/// что было, — иначе сбой сети стирал бы название в списке.
/// </summary>
public class ChatTitleServiceTests
{
    private const string DefaultName = "Чат — Аналитика — 13.08.2026 14:20";

    [Theory]
    // Модель почти всегда оборачивает название в кавычки.
    [InlineData("\"Выручка по месяцам\"", "Выручка по месяцам")]
    [InlineData("«Выручка по месяцам»", "Выручка по месяцам")]
    [InlineData("**Выручка по месяцам**", "Выручка по месяцам")]
    // Точка в конце названия в списке выглядит опечаткой.
    [InlineData("Выручка по месяцам.", "Выручка по месяцам")]
    // Перевод строки ломает вёрстку строки сайдбара.
    [InlineData("Выручка\nпо месяцам", "Выручка по месяцам")]
    [InlineData("  Выручка   по   месяцам  ", "Выручка по месяцам")]
    public void Sanitize_cleans_model_formatting(string raw, string expected)
    {
        Assert.Equal(expected, ChatTitleService.Sanitize(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    [InlineData("...")]
    public void Sanitize_returns_null_for_empty_answers(string? raw)
    {
        Assert.Null(ChatTitleService.Sanitize(raw));
    }

    [Fact]
    public void Sanitize_trims_long_titles_on_word_boundary()
    {
        var raw = string.Join(' ', Enumerable.Repeat("выручка", 20));

        var title = ChatTitleService.Sanitize(raw);

        Assert.NotNull(title);
        Assert.True(title!.Length <= 61, $"длина {title.Length}: {title}");
        Assert.EndsWith("…", title);
        // Обрезка по слову: последнее слово не должно оказаться огрызком.
        Assert.DoesNotContain("выр…", title);
    }

    [Fact]
    public async Task Generated_title_replaces_default_name()
    {
        await using var db = await CreateDbWithChatAsync();

        var model = new StubModelClient("\"Выручка по месяцам за 2024\"");
        var service = CreateService(db, model);

        await service.GenerateForFirstMessageAsync(1, "покажи выручку по месяцам за 2024 год");

        var chat = await db.Chats.FirstAsync(item => item.Id == 1);
        Assert.Equal("Выручка по месяцам за 2024", chat.Name);
    }

    /// <summary>
    /// Тулы в этом запросе только удорожали бы его: модель должна ответить строкой,
    /// а не пойти в базу. Заодно проверяем, что вопрос действительно доехал.
    /// </summary>
    [Fact]
    public async Task Title_request_carries_the_question_and_no_tools()
    {
        await using var db = await CreateDbWithChatAsync();

        var model = new StubModelClient("Выручка по месяцам");
        var service = CreateService(db, model);

        await service.GenerateForFirstMessageAsync(1, "покажи выручку по месяцам");

        Assert.NotNull(model.LastRequest);
        Assert.Empty(model.LastRequest!.Tools);
        var user = Assert.Single(model.LastRequest.History);
        Assert.Equal("покажи выручку по месяцам", Assert.IsType<UserMessageItem>(user).Text);
    }

    [Fact]
    public async Task Model_failure_keeps_original_name()
    {
        await using var db = await CreateDbWithChatAsync();

        var model = new StubModelClient(new InvalidOperationException("провайдер ответил 500"));
        var service = CreateService(db, model);

        // Ход агента продолжается независимо от названия — исключение наружу не выходит.
        await service.GenerateForFirstMessageAsync(1, "покажи выручку");

        var chat = await db.Chats.FirstAsync(item => item.Id == 1);
        Assert.Equal(DefaultName, chat.Name);
    }

    [Fact]
    public async Task Empty_model_answer_keeps_original_name()
    {
        await using var db = await CreateDbWithChatAsync();

        var service = CreateService(db, new StubModelClient("   "));

        await service.GenerateForFirstMessageAsync(1, "покажи выручку");

        var chat = await db.Chats.FirstAsync(item => item.Id == 1);
        Assert.Equal(DefaultName, chat.Name);
    }

    [Fact]
    public async Task Disabled_generation_does_not_call_the_model()
    {
        await using var db = await CreateDbWithChatAsync();

        var model = new StubModelClient("Выручка по месяцам");
        var service = CreateService(db, model, enabled: false);

        await service.GenerateForFirstMessageAsync(1, "покажи выручку");

        Assert.Null(model.LastRequest);
        var chat = await db.Chats.FirstAsync(item => item.Id == 1);
        Assert.Equal(DefaultName, chat.Name);
    }

    /// <summary>
    /// Чат обязательно с проектом: у сущности стоит фильтр !Chat.Project.IsDeleted,
    /// и без связанного проекта чат не виден ни одному запросу.
    /// </summary>
    private static async Task<AppDbContext> CreateDbWithChatAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("chat-title-" + Guid.NewGuid().ToString("n"))
            .Options;

        var db = new AppDbContext(options);

        db.Projects.Add(new Project { Id = 1, Name = "Аналитика", OrganizationId = 1 });
        db.Chats.Add(new Chat { Id = 1, ProjectId = 1, OwnerId = Guid.NewGuid(), Name = DefaultName });
        await db.SaveChangesAsync();

        return db;
    }

    private static ChatTitleService CreateService(
        AppDbContext db,
        IModelClient modelClient,
        bool enabled = true)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Chat:TitleGeneration:Enabled"] = enabled ? "true" : "false"
            })
            .Build();

        // Настоящий IHubContext без подключений: рассылка уходит в никуда,
        // а писать заглушку на IHubClients/IClientProxy незачем.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        var provider = services.BuildServiceProvider();

        return new ChatTitleService(
            db,
            modelClient,
            provider.GetRequiredService<IHubContext<ChatHub>>(),
            new TestHashIdEncoder(),
            configuration,
            provider.GetRequiredService<ILogger<ChatTitleService>>());
    }

    private sealed class StubModelClient : IModelClient
    {
        private readonly string? _answer;
        private readonly Exception? _error;

        public StubModelClient(string answer) => _answer = answer;

        public StubModelClient(Exception error) => _error = error;

        public ModelRequest? LastRequest { get; private set; }

        public async IAsyncEnumerable<ModelStreamEvent> StreamAsync(
            ModelRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            LastRequest = request;

            if (_error is not null)
                throw _error;

            // Ответ приходит дельтами — склейка на стороне сервиса тоже под проверкой.
            foreach (var chunk in _answer!.Chunk(4))
                yield return new TextDeltaEvent(new string(chunk));

            yield return new StreamCompletedEvent(null);
        }
    }

    private sealed class TestHashIdEncoder : IHashIdEncoder
    {
        public string Encode(long id) => id.ToString();

        public long Decode(string hashId) => long.TryParse(hashId, out var value) ? value : 0;
    }
}

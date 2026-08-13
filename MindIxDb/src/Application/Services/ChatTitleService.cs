using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Application.Services;

/// <summary>
/// Генерация названия чата отдельным дешёвым вызовом модели.
///
/// Сознательно мимо TurnRunner: тому нужны схема базы, тулы и цикл итераций,
/// а здесь нужна одна строка по одному вопросу. Тулов не даём вовсе — это
/// снимает reasoning-режим у провайдера и оставляет один короткий ответ.
/// </summary>
public sealed class ChatTitleService : IChatTitleService
{
    /// <summary>Больше в сайдбар всё равно не помещается.</summary>
    private const int MaxTitleLength = 60;

    /// <summary>Хвост длинного вопроса названию не помогает, но платить за него пришлось бы.</summary>
    private const int MaxQuestionLength = 1000;

    private const string TitlePrompt =
        """
        Ты придумываешь название чата с аналитиком данных по первому вопросу пользователя.

        Правила:
        - от 2 до 6 слов;
        - на языке вопроса;
        - по существу вопроса: что именно спрашивают и о каких данных;
        - без кавычек, без точки в конце, без слов «чат», «запрос», «анализ данных»;
        - если вопрос бессмысленный или пустой — ответь: Новый чат.

        Ответь ровно одной строкой — самим названием, без пояснений.
        """;

    private static readonly Regex WhitespaceRun = new(@"\s+", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly IModelClient _modelClient;
    private readonly IHubContext<ChatHub> _hub;
    private readonly IHashIdEncoder _hashId;
    private readonly IConfiguration _config;
    private readonly ILogger<ChatTitleService> _logger;

    public ChatTitleService(
        AppDbContext db,
        IModelClient modelClient,
        IHubContext<ChatHub> hub,
        IHashIdEncoder hashId,
        IConfiguration config,
        ILogger<ChatTitleService> logger)
    {
        _db = db;
        _modelClient = modelClient;
        _hub = hub;
        _hashId = hashId;
        _config = config;
        _logger = logger;
    }

    public async Task GenerateForFirstMessageAsync(long chatId, string question, CancellationToken ct = default)
    {
        if (!_config.GetValue("Chat:TitleGeneration:Enabled", true))
            return;

        if (string.IsNullOrWhiteSpace(question))
            return;

        try
        {
            var chat = await _db.Chats.FirstOrDefaultAsync(item => item.Id == chatId, ct);
            if (chat is null)
                return;

            var raw = await AskModelAsync(question, ct);
            var title = Sanitize(raw);

            // Пустой или мусорный ответ — не повод портить список: служебное имя
            // хотя бы содержит проект и дату.
            if (title is null)
                return;

            chat.Name = title;
            await _db.SaveChangesAsync(ct);

            await _hub.Clients
                .Group("chat_" + chatId)
                .SendAsync("chatRenamed", new { chatId = _hashId.Encode(chatId), name = title }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось сгенерировать название чата {ChatId}", chatId);
        }
    }

    private async Task<string> AskModelAsync(string question, CancellationToken ct)
    {
        var request = new ModelRequest
        {
            SystemPrompt = TitlePrompt,
            History = new ThreadItem[] { new UserMessageItem(Shorten(question)) },
            Tools = Array.Empty<ToolSpec>(),
            Model = _config["Chat:TitleGeneration:Model"],
            // Название — не задача для рассуждений: reasoning здесь только добавил бы
            // секунды и токены к запросу на пять слов.
            ReasoningEffort = "none"
        };

        var text = new StringBuilder();

        await foreach (var modelEvent in _modelClient.StreamAsync(request, ct))
        {
            if (modelEvent is TextDeltaEvent delta)
                text.Append(delta.Text);
        }

        return text.ToString();
    }

    private static string Shorten(string question) =>
        question.Length <= MaxQuestionLength ? question : question[..MaxQuestionLength];

    /// <summary>
    /// Приведение ответа модели к строке, которую не стыдно показать в списке.
    ///
    /// Модель регулярно возвращает название в кавычках, с точкой на конце или
    /// разбитым на строки — в UI это едет, поэтому чистим здесь, а не в шаблоне.
    /// Возвращает null, если после чистки не осталось ничего осмысленного.
    /// </summary>
    public static string? Sanitize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var text = WhitespaceRun.Replace(raw, " ").Trim();
        text = text.Trim('"', '\'', '«', '»', '`', '*').Trim();
        text = text.TrimEnd('.', '!', ':', ';', ',').Trim();

        if (text.Length == 0)
            return null;

        if (text.Length > MaxTitleLength)
        {
            var cut = text[..MaxTitleLength];
            var lastSpace = cut.LastIndexOf(' ');

            // Режем по слову, но только если от названия останется больше половины —
            // иначе обрывок хуже, чем жёсткая обрезка.
            if (lastSpace > MaxTitleLength / 2)
                cut = cut[..lastSpace];

            text = cut.TrimEnd() + "…";
        }

        return text;
    }
}

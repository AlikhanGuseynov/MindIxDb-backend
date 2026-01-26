using Microsoft.Extensions.Configuration;
using MindIxDb.Domain.Entities;
using Xunit;

public class ChatSummaryServiceTests
{
    [Fact]
    public async Task EnsureUpToDateAsync_SummarizesNewMessagesAndPersistsCursor()
    {
        await using var db = TestDbFactory.CreateContext();
        var chatId = 42L;
        var botId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        db.Chats.Add(new Chat
        {
            Id = chatId,
            ProjectId = 1,
            OwnerId = userId,
            Name = "Test",
            AccessType = ChatAccessType.Private
        });

        var firstMessageAt = DateTime.UtcNow.AddMinutes(-2);
        var secondMessageAt = DateTime.UtcNow.AddMinutes(-1);

        db.Messages.Add(new Message
        {
            Id = Guid.NewGuid(),
            ChatId = chatId,
            SenderId = userId,
            Question = "Сколько заказов?",
            CreatedAt = firstMessageAt,
            Status = MessageStatus.Success
        });

        db.Messages.Add(new Message
        {
            Id = Guid.NewGuid(),
            ChatId = chatId,
            SenderId = botId,
            Answer = "Ответ: 10",
            CreatedAt = secondMessageAt,
            Status = MessageStatus.Success
        });

        await db.SaveChangesAsync();

        var provider = new FakeAiProvider { Response = "Краткое резюме." };
        var factory = new FakeAiProviderFactory(provider);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["System:BotUserId"] = botId.ToString(),
                ["Chat:SummaryEnabled"] = "true",
                ["Chat:SummaryMaxChars"] = "900"
            })
            .Build();

        var service = new ChatSummaryService(db, factory, config);

        var summary = await service.EnsureUpToDateAsync(chatId, 12, CancellationToken.None);

        Assert.Equal("Краткое резюме.", summary);
        Assert.Equal(1, provider.CallCount);
        Assert.Contains("Сколько заказов?", provider.LastPrompt);
        Assert.Contains("Ответ: 10", provider.LastPrompt);

        var stored = await db.ChatSummaries.FindAsync(chatId);
        Assert.NotNull(stored);
        Assert.Equal(secondMessageAt, stored!.UpToMessageCreatedAtUtc);
    }

    [Fact]
    public async Task EnsureUpToDateAsync_DoesNotCallAiWhenNoNewMessages()
    {
        await using var db = TestDbFactory.CreateContext();
        var chatId = 7L;
        var botId = Guid.NewGuid();

        db.Chats.Add(new Chat
        {
            Id = chatId,
            ProjectId = 1,
            OwnerId = Guid.NewGuid(),
            Name = "Test",
            AccessType = ChatAccessType.Private
        });

        var summary = new ChatSummary
        {
            ChatId = chatId,
            SummaryText = "Итог.",
            UpToMessageCreatedAtUtc = DateTime.UtcNow
        };

        db.ChatSummaries.Add(summary);
        await db.SaveChangesAsync();

        var provider = new FakeAiProvider { Response = "Новое резюме." };
        var factory = new FakeAiProviderFactory(provider);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["System:BotUserId"] = botId.ToString(),
                ["Chat:SummaryEnabled"] = "true",
                ["Chat:SummaryMaxChars"] = "900"
            })
            .Build();

        var service = new ChatSummaryService(db, factory, config);

        var updated = await service.EnsureUpToDateAsync(chatId, 12, CancellationToken.None);

        Assert.Equal("Итог.", updated);
        Assert.Equal(0, provider.CallCount);
    }
}

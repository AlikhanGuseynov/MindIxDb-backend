using Microsoft.AspNetCore.SignalR;

public class ChatHub : Hub
{
    private const string ChatGroupPrefix = "chat_";

    // Подключение к конкретной комнате чата
    public async Task JoinChatGroup(long chatId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, ChatGroupPrefix + chatId);
    }

    // Отключение от группы (если нужно)
    public async Task LeaveChatGroup(long chatId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, ChatGroupPrefix + chatId);
    }

    // Пользователь отправляет новое сообщение
    public async Task SendMessage(long chatId, string text)
    {
        var userId = Context.UserIdentifier;
        var senderGuid = Guid.Parse(userId!);

        // Тут можно сохранить сообщение в базу
        var newMessage = new
        {
            messageId = 0, // при сохранении в базу можно вернуть
            chatId,
            senderId = senderGuid,
            question = text,
            createdAt = DateTime.UtcNow
        };

        // Отправляем всем участникам чата
        await Clients.Group(ChatGroupPrefix + chatId)
            .SendAsync("newMessage", newMessage);
    }
}
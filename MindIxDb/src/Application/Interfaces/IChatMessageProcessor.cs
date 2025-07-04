public interface IChatMessageProcessor
{
    Task<Message> HandleUserMessageAsync(long chatId, Guid senderId, string question);
}
public interface IChatMessageProcessor
{
    Task<Message> HandleUserMessageAsync(long chatId, Guid senderId, string question);
    Task<Message?> ResumeAgentLoopAsync(long chatId, Guid senderId, Guid botMessageId, string userInput);
}

public interface IAiProvider
{
    Task<string> GenerateAnswerAsync(string prompt, CancellationToken cancellationToken = default);
}
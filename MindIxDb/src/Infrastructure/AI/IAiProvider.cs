public interface IAiProvider
{
    Task<string> GenerateAnswerAsync(string prompt, string model, CancellationToken cancellationToken = default);
}
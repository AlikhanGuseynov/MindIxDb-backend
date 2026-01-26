public sealed class FakeAiProvider : IAiProvider
{
    public int CallCount { get; private set; }
    public string? LastPrompt { get; private set; }
    public string Response { get; set; } = string.Empty;

    public Task<string> GenerateAnswerAsync(string prompt, CancellationToken cancellationToken = default)
    {
        CallCount++;
        LastPrompt = prompt;
        return Task.FromResult(Response);
    }
}

public sealed class FakeAiProviderFactory : IAiProviderFactory
{
    private readonly IAiProvider _provider;

    public FakeAiProviderFactory(IAiProvider provider)
    {
        _provider = provider;
    }

    public IAiProvider GetProvider(AiModel model)
    {
        return _provider;
    }
}

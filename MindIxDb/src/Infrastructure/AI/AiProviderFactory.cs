using mindixdb.Infrastructure.AI;

public class AiProviderFactory
{
    private readonly IServiceProvider _sp;

    public AiProviderFactory(IServiceProvider sp)
    {
        _sp = sp;
    }

    public IAiProvider GetProvider(string providerName)
    {
        return providerName.ToLower() switch
        {
            "openai" => _sp.GetRequiredService<OpenAiProvider>(),
            "gemini" => _sp.GetRequiredService<GeminiProvider>(),
            "deepseek" => _sp.GetRequiredService<DeepSeekProvider>(),
            _ => throw new Exception($"AI-провайдер не найден: {providerName}")
        };
    }
}
using mindixdb.Infrastructure.AI;

public class AiProviderFactory
{
    private readonly IServiceProvider _sp;

    public AiProviderFactory(IServiceProvider sp)
    {
        _sp = sp;
    }

    public IAiProvider GetProvider(AiProviderRequest request)
    {
        return request.Provider.ToLower() switch
        {
            "openai" => ActivatorUtilities.CreateInstance<OpenAiProvider>(_sp, request.Model),
            "deepseek" => ActivatorUtilities.CreateInstance<DeepSeekProvider>(_sp, request.Model),
            "gemini" => ActivatorUtilities.CreateInstance<GeminiProvider>(_sp, request.Model),
            _ => throw new Exception($"AI-провайдер не найден: {request.Provider}")
        };
    }
}
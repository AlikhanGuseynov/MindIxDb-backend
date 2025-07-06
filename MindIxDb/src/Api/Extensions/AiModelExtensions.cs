using mindixdb.Infrastructure.AI;

public static class AiModelExtensions
{
    public static (Type providerType, string modelName) GetProviderInfo(this AiModel model)
    {
        return model switch
        {
            AiModel.Gpt35Turbo => (typeof(OpenAiProvider), "gpt-3.5-turbo"),
            AiModel.Gpt4 => (typeof(OpenAiProvider), "gpt-4"),
            AiModel.Gpt41 => (typeof(OpenAiProvider), "gpt-4.1"),
            AiModel.Gpt41Mini => (typeof(OpenAiProvider), "gpt-4.1-mini"),
            AiModel.DeepSeekChat => (typeof(DeepSeekProvider), "deepseek-chat"),
            AiModel.GeminiPro => (typeof(GeminiProvider), "gemini-pro"),
            _ => throw new ArgumentOutOfRangeException(nameof(model), $"Неизвестная модель: {model}")
        };
    }
}
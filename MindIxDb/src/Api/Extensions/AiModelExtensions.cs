using mindixdb.Infrastructure.AI;

public static class AiModelExtensions
{
    public static (Type providerType, string modelName) GetProviderInfo(this AiModel model)
    {
        return model switch
        {
            AiModel.Gpt35Turbo => (typeof(OpenAiProvider), "gpt-3.5-turbo"),
            AiModel.Gpt4 => (typeof(OpenAiProvider), "gpt-4"),
            AiModel.DeepSeekChat => (typeof(DeepSeekProvider), "deepseek-chat"),
            AiModel.GeminiPro => (typeof(GeminiProvider), "gemini-pro"),
            _ => throw new ArgumentOutOfRangeException(nameof(model), $"Неизвестная модель: {model}")
        };
    }
}
public class AiProviderFactory : IAiProviderFactory
{
    private readonly IServiceProvider _sp;

    public AiProviderFactory(IServiceProvider sp)
    {
        _sp = sp;
    }

    public IAiProvider GetProvider(AiModel model)
    {
        var (providerType, modelName) = model.GetProviderInfo();
        return (IAiProvider)ActivatorUtilities.CreateInstance(_sp, providerType, modelName);
    }
}

using Microsoft.Extensions.Logging;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class ControllerV2 : IController
{
    private static readonly TimeSpan LlmTimeout = TimeSpan.FromSeconds(3);

    private readonly IAiProviderFactory _aiFactory;
    private readonly ControllerPromptBuilderV2 _promptBuilder;
    private readonly ControllerResponseValidator _validator;
    private readonly ControllerV1 _fallback;
    private readonly ILogger<ControllerV2> _logger;

    public ControllerV2(
        IAiProviderFactory aiFactory,
        ControllerPromptBuilderV2 promptBuilder,
        ControllerResponseValidator validator,
        ControllerV1 fallback,
        ILogger<ControllerV2> logger)
    {
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
        _validator = validator;
        _fallback = fallback;
        _logger = logger;
    }

    public ControllerDecision Decide(ControllerInput input)
    {
        var prompt = _promptBuilder.BuildPrompt(input);
        string response;

        try
        {
            using var cts = new CancellationTokenSource(LlmTimeout);
            var provider = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            response = provider.GenerateAnswerAsync(prompt, cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ControllerV2 LLM call failed, falling back to ControllerV1.");
            return _fallback.Decide(input);
        }

        var validation = _validator.Validate(response);
        if (!validation.IsValid || validation.Decision == null)
        {
            _logger.LogWarning("ControllerV2 response invalid ({Reason}), falling back to ControllerV1.", validation.Error);
            return _fallback.Decide(input);
        }

        var decision = validation.Decision;
        if (decision.AskUser != null)
        {
            if (string.IsNullOrWhiteSpace(decision.AskUser.QuestionId))
                decision.AskUser.QuestionId = Guid.NewGuid().ToString();
            if (decision.AskUser.CreatedAtUtc == default)
                decision.AskUser.CreatedAtUtc = DateTime.UtcNow;
        }

        return decision;
    }
}

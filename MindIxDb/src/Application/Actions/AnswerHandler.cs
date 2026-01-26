using MindIxDb.Application.Orchestration;

public sealed class AnswerHandler : IActionHandler
{
    private readonly IAiProviderFactory _ai;

    public AnswerHandler(IAiProviderFactory ai)
    {
        _ai = ai;
    }

    public string Type => "Answer";

    public async Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct)
    {
        var question = step.Args.TryGetProperty("question", out var q)
            ? q.GetString()
            : null;

        // Если вопрос не передан в args, можно взять его из контекста
        if (string.IsNullOrWhiteSpace(question))
            question = "Ответь пользователю на его вопрос, кратко и по делу.";

        var provider = _ai.GetProvider(AiModel.Gpt41Mini);
        var text = await provider.GenerateAnswerAsync(question);

        return new StepResult(step.Id, Type, text);
    }
}

using System.Text.Json;
using MindIxDb.Application.Orchestration;

public sealed class ExplainHandler : IActionHandler
{
    private readonly IAiProviderFactory _ai;

    public ExplainHandler(IAiProviderFactory ai)
    {
        _ai = ai;
    }

    public string Type => "Explain";

    public async Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct)
    {
        var sourceId = step.Args.GetProperty("sourceStepId").GetString()!;
        if (!ctx.Results.TryGetValue(sourceId, out var source))
            throw new Exception($"source step '{sourceId}' not found");

        var provider = _ai.GetProvider(AiModel.Gpt41Mini);
        var prompt =
            $"Кратко, по делу, бизнес‑языком объясни результат запроса:\n" +
            $"{JsonSerializer.Serialize(TableDataCompactor.CompactForAi(source.Data))}";
        var text = await provider.GenerateAnswerAsync(prompt);

        return new StepResult(step.Id, Type, text);
    }
}

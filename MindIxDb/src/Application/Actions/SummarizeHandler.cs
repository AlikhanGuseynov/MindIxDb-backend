using System.Text.Json;
using MindIxDb.Application.Orchestration;

public sealed class SummarizeHandler : IActionHandler
{
    private readonly IAiProviderFactory _ai;

    public SummarizeHandler(IAiProviderFactory ai)
    {
        _ai = ai;
    }

    public string Type => "Summarize";

    public async Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct)
    {
        var use = step.Args.TryGetProperty("use", out var arr)
            ? arr.EnumerateArray().Select(x => x.GetString()!).ToArray()
            : Array.Empty<string>();
        var picked = use.Select(id => ctx.Results.TryGetValue(id, out var r) ? r : null).Where(r => r != null)
            .ToArray();

        var provider = _ai.GetProvider(AiModel.Gpt41Mini);
        var prompt = "Собери финальный ответ для пользователя по этим частям (кратко, цифры и выводы, без воды):\n" +
                     JsonSerializer.Serialize(picked.Select(p => new
                     {
                         p!.Type,
                         p.Text,
                         Data = TableDataCompactor.CompactForAi(p.Data)
                     }));

        var text = await provider.GenerateAnswerAsync(prompt);
        return new StepResult(step.Id, Type, text);
    }
}

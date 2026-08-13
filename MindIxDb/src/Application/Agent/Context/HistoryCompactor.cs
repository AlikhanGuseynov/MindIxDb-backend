using System.Text;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;

namespace MindIxDb.Application.Agent.Context;

/// <summary>
/// Сворачивает начало истории в сводку через ту же модель.
///
/// Отличие от прежнего ChatSummaryService принципиальное: тот брал последние 12
/// сообщений и сжимал их в 900 символов пересказа для пользователя. Здесь сводка
/// пишется как передача смены другой модели — в неё попадают выполненные запросы,
/// найденные цифры и следующие шаги, а не литературный пересказ диалога.
/// </summary>
public sealed class HistoryCompactor : IHistoryCompactor
{
    private readonly IModelClient _modelClient;

    public HistoryCompactor(IModelClient modelClient) => _modelClient = modelClient;

    public async Task<string> SummarizeAsync(
        IReadOnlyList<ThreadItem> itemsToCompact,
        CancellationToken ct = default)
    {
        if (itemsToCompact.Count == 0)
            return string.Empty;

        var request = new ModelRequest
        {
            SystemPrompt = CompactionPrompt.Text,
            History = itemsToCompact,
            Tools = Array.Empty<ToolSpec>()
        };

        var summary = new StringBuilder();

        await foreach (var modelEvent in _modelClient.StreamAsync(request, ct))
        {
            if (modelEvent is TextDeltaEvent delta)
                summary.Append(delta.Text);
        }

        // Пустая сводка хуже отсутствия компакции: история схлопнется в ничто.
        return summary.Length == 0
            ? "Сводка предыдущей части работы недоступна."
            : summary.ToString();
    }
}

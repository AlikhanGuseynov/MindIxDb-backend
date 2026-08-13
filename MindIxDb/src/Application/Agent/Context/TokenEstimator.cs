using System.Text;
using MindIxDb.Application.Agent.Protocol;

namespace MindIxDb.Application.Agent.Context;

/// <summary>
/// Грубая оценка размера истории в токенах.
///
/// Намеренно не используется токенизатор: он стоит времени на каждой итерации,
/// а нам нужно лишь понять, пора ли компактить. Байты / 4 — заниженная оценка
/// с запасом, того же порядка, что и в Codex.
/// </summary>
public static class TokenEstimator
{
    private const int BytesPerToken = 4;

    public static int Estimate(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        var bytes = Encoding.UTF8.GetByteCount(text);
        return (bytes + BytesPerToken - 1) / BytesPerToken;
    }

    public static int Estimate(ThreadItem item) => item switch
    {
        UserMessageItem message => Estimate(message.Text),
        AssistantMessageItem message => Estimate(message.Text),
        // Имя тула и обёртка JSON тоже занимают место — накидываем на служебку.
        ToolCallItem call => Estimate(call.ArgumentsJson) + Estimate(call.ToolName) + 8,
        ToolResultItem result => Estimate(result.Content) + 8,
        CompactionItem compaction => Estimate(compaction.Summary),
        _ => 0
    };

    public static int Estimate(IEnumerable<ThreadItem> items) => items.Sum(Estimate);
}

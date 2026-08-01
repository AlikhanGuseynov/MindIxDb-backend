using MindIxDb.Application.Agent.Context;
using MindIxDb.Application.Agent.Protocol;

namespace MindIxDb.Tests.Agent;

/// <summary>
/// Инвариант компакции: пара «вызов тула — его результат» не разрывается.
///
/// Это не формальность. Разрыв пары — типовая причина того, что агент «забывает»:
/// модель видит вызов без результата, достраивает недостающее выдумкой и заново
/// выполняет уже сделанную работу.
/// </summary>
public class ConversationHistoryTests
{
    [Fact]
    public void Compaction_keeps_tool_call_and_result_together()
    {
        var history = new ConversationHistory();

        // Три хода, в каждом — вызов тула и его результат.
        for (var turn = 0; turn < 3; turn++)
        {
            history.Append(new UserMessageItem(new string('в', 400)));
            history.Append(new ToolCallItem($"call-{turn}", "execute_sql", "{\"sql\":\"select 1\"}"));
            history.Append(new ToolResultItem($"call-{turn}", "execute_sql", new string('р', 400), true));
            history.Append(new AssistantMessageItem($"ответ {turn}"));
        }

        var cut = history.FindCompactionCut(keepRecentTokens: 200);

        Assert.True(cut > 0);
        Assert.True(ConversationHistory.IsTurnBoundary(history.Items[cut]));

        history.ApplyCompaction(cut, "сводка");

        Assert.True(history.ArePairsIntact(), "компакция разорвала пару вызов/результат");
        Assert.IsType<CompactionItem>(history.Items[0]);
    }

    [Fact]
    public void FindCompactionCut_returns_zero_when_history_is_short()
    {
        var history = new ConversationHistory();
        history.Append(new UserMessageItem("привет"));
        history.Append(new AssistantMessageItem("здравствуйте"));

        Assert.Equal(0, history.FindCompactionCut(keepRecentTokens: 100_000));
    }

    [Fact]
    public void ApplyCompaction_is_noop_for_out_of_range_cut()
    {
        var history = new ConversationHistory();
        history.Append(new UserMessageItem("вопрос"));

        Assert.Equal(0, history.ApplyCompaction(0, "сводка"));
        Assert.Equal(0, history.ApplyCompaction(5, "сводка"));
        Assert.Single(history.Items);
    }

    [Fact]
    public void ArePairsIntact_detects_orphaned_tool_call()
    {
        var history = new ConversationHistory();
        history.Append(new UserMessageItem("вопрос"));
        history.Append(new ToolCallItem("call-1", "execute_sql", "{}"));

        Assert.False(history.ArePairsIntact());
    }

    [Fact]
    public void Only_user_message_is_a_turn_boundary()
    {
        Assert.True(ConversationHistory.IsTurnBoundary(new UserMessageItem("вопрос")));
        Assert.False(ConversationHistory.IsTurnBoundary(new AssistantMessageItem("ответ")));
        Assert.False(ConversationHistory.IsTurnBoundary(new ToolCallItem("c", "t", "{}")));
        Assert.False(ConversationHistory.IsTurnBoundary(new ToolResultItem("c", "t", "", true)));
    }
}

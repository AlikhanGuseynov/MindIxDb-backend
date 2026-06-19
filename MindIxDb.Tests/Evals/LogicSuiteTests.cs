using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Tests.Evals;

public class LogicSuiteTests
{
    [Fact]
    public void Single_question_suite_has_ten_cases_per_difficulty()
    {
        var suite = LogicSuiteLoader.LoadQuestions(LogicSuiteLoader.DefaultDirectory);

        Assert.Equal(30, suite.Questions.Count);
        Assert.Equal(10, suite.Questions.Count(x => x.Difficulty == "easy"));
        Assert.Equal(10, suite.Questions.Count(x => x.Difficulty == "medium"));
        Assert.Equal(10, suite.Questions.Count(x => x.Difficulty == "hard"));
        Assert.Equal(30, suite.Questions.Select(x => x.Id).Distinct().Count());
        Assert.All(suite.Questions, x =>
        {
            Assert.False(string.IsNullOrWhiteSpace(x.Question));
            Assert.False(string.IsNullOrWhiteSpace(x.ExpectedBehavior));
        });
    }

    [Fact]
    public void Conversation_suite_has_ten_five_turn_chains()
    {
        var suite = LogicSuiteLoader.LoadConversations(LogicSuiteLoader.DefaultDirectory);

        Assert.Equal(10, suite.Conversations.Count);
        Assert.Equal(10, suite.Conversations.Select(x => x.Id).Distinct().Count());
        Assert.All(suite.Conversations, conversation =>
        {
            Assert.Equal(5, conversation.Turns.Count);
            Assert.False(string.IsNullOrWhiteSpace(conversation.Focus));
            Assert.All(conversation.Turns, turn =>
            {
                Assert.False(string.IsNullOrWhiteSpace(turn.Question));
                Assert.False(string.IsNullOrWhiteSpace(turn.ExpectedBehavior));
            });
        });
    }
}

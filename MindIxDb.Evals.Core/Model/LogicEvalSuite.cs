using System.Text.Json;

namespace MindIxDb.Evals.Core.Model;

public sealed class LogicQuestionSuite
{
    public List<LogicQuestionCase> Questions { get; init; } = new();
}

public sealed class LogicQuestionCase
{
    public string Id { get; init; } = string.Empty;
    public string Difficulty { get; init; } = string.Empty;
    public string Question { get; init; } = string.Empty;
    public string ExpectedBehavior { get; init; } = string.Empty;
    public List<string> FailureSignals { get; init; } = new();
}

public sealed class LogicConversationSuite
{
    public List<LogicConversationCase> Conversations { get; init; } = new();
}

public sealed class LogicConversationCase
{
    public string Id { get; init; } = string.Empty;
    public string Focus { get; init; } = string.Empty;
    public List<LogicConversationTurn> Turns { get; init; } = new();
}

public sealed class LogicConversationTurn
{
    public string Question { get; init; } = string.Empty;
    public string ExpectedBehavior { get; init; } = string.Empty;
}

public static class LogicSuiteLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static LogicQuestionSuite LoadQuestions(string directory)
        => Load<LogicQuestionSuite>(Path.Combine(directory, "single-questions.json"));

    public static LogicConversationSuite LoadConversations(string directory)
        => Load<LogicConversationSuite>(Path.Combine(directory, "conversations.json"));

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "logic-suites");

    private static T Load<T>(string path)
        => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
           ?? throw new InvalidOperationException($"Could not parse logic eval suite: {path}");
}

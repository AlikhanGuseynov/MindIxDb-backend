using Xunit;

public class SignalRContractCompatibilityTests
{
    [Fact]
    public void ChatMessageProcessor_StillUsesExpectedSignalREventNames()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MindIxDb/src/Application/Services/ChatMessageProcessor.cs")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var sourcePath = Path.Combine(dir!.FullName, "MindIxDb/src/Application/Services/ChatMessageProcessor.cs");
        var source = File.ReadAllText(sourcePath);

        Assert.Contains("\"newMessage\"", source);
        Assert.Contains("\"updateStatus\"", source);
        Assert.Contains("\"stepStarted\"", source);
        Assert.Contains("\"stepCompleted\"", source);
        Assert.Contains("\"messagePartAdded\"", source);
        Assert.Contains("\"updateMessage\"", source);
    }
}

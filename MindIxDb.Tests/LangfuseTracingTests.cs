using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MindIxDb.Infrastructure.Observability;
using Xunit;

public class LangfuseTracingTests
{
    [Fact]
    public void StartRootSessionActivity_CreatesRootActivityWithoutParent()
    {
        var tracing = new LangfuseTracing(Options.Create(new LangfuseOptions()), new FakeHostEnvironment(), new FakeHashIdEncoder());
        using var parent = new Activity("parent").Start();
        Activity.Current = parent;

        using var activity = tracing.StartRootSessionActivity("1", 1, Guid.NewGuid(), Guid.NewGuid());

        Assert.NotNull(activity);
        Assert.Equal(default(ActivitySpanId), activity!.ParentSpanId);
        Assert.Null(activity.ParentId);
        Assert.NotEqual(parent.TraceId, activity.TraceId);
    }

    [Fact]
    public void StartRootSessionActivity_GeneratesUniqueTraceIds()
    {
        var tracing = new LangfuseTracing(Options.Create(new LangfuseOptions()), new FakeHostEnvironment(), new FakeHashIdEncoder());

        using var first = tracing.StartRootSessionActivity("1", 1, Guid.NewGuid(), Guid.NewGuid());
        using var second = tracing.StartRootSessionActivity("2", 2, Guid.NewGuid(), Guid.NewGuid());

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first!.TraceId, second!.TraceId);
    }

    [Fact]
    public void ClearActivityContext_SetsActivityCurrentToNull()
    {
        using var activity = new Activity("test").Start();
        Activity.Current = activity;

        LangfuseTracing.ClearActivityContext();

        Assert.Null(Activity.Current);
    }

    [Fact]
    public void MultipleMessages_EachGetsIsolatedRootTrace()
    {
        // Simulates SignalR scenario: multiple messages without browser refresh
        var tracing = new LangfuseTracing(Options.Create(new LangfuseOptions()), new FakeHostEnvironment(), new FakeHashIdEncoder());
        var traceIds = new List<ActivityTraceId>();

        for (int i = 0; i < 3; i++)
        {
            try
            {
                using var activity = tracing.StartRootSessionActivity(
                    "chat1",
                    1,
                    Guid.NewGuid(),
                    Guid.NewGuid());

                Assert.NotNull(activity);
                Assert.Equal(default(ActivitySpanId), activity!.ParentSpanId);
                traceIds.Add(activity.TraceId);
            }
            finally
            {
                LangfuseTracing.ClearActivityContext();
            }
        }

        // Each message should have its own unique trace
        Assert.Equal(3, traceIds.Distinct().Count());
    }

    private sealed class FakeHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "MindIxDb.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeHashIdEncoder : IHashIdEncoder
    {
        public string Encode(long id) => $"encoded_{id}";
        public long Decode(string hashId) => long.Parse(hashId.Replace("encoded_", ""));
    }
}

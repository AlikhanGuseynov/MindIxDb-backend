using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using MindIxDb.Infrastructure.Observability;
using Xunit;

public class LangfuseTracingTests
{
    [Fact]
    public void StartRootSessionActivity_CreatesRootActivityWithoutParent()
    {
        var tracing = new LangfuseTracing(Options.Create(new LangfuseOptions()), new FakeHostEnvironment());
        using var parent = new Activity("parent").Start();
        Activity.Current = parent;

        using var activity = tracing.StartRootSessionActivity("1", 1, Guid.NewGuid(), Guid.NewGuid(), "trace-name");

        Assert.NotNull(activity);
        Assert.Equal(default(ActivitySpanId), activity!.ParentSpanId);
        Assert.Null(activity.ParentId);
        Assert.NotEqual(parent.TraceId, activity.TraceId);
    }

    [Fact]
    public void StartRootSessionActivity_GeneratesUniqueTraceIds()
    {
        var tracing = new LangfuseTracing(Options.Create(new LangfuseOptions()), new FakeHostEnvironment());

        using var first = tracing.StartRootSessionActivity("1", 1, Guid.NewGuid(), Guid.NewGuid(), "trace-one");
        using var second = tracing.StartRootSessionActivity("2", 2, Guid.NewGuid(), Guid.NewGuid(), "trace-two");

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first!.TraceId, second!.TraceId);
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
}

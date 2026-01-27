using System.Diagnostics;

namespace MindIxDb.Infrastructure.Observability;

public sealed class LangfuseDiagnosticsHostedService : IHostedService
{
    private readonly LangfuseTracing _tracing;
    private readonly ILogger<LangfuseDiagnosticsHostedService> _logger;

    public LangfuseDiagnosticsHostedService(
        LangfuseTracing tracing,
        ILogger<LangfuseDiagnosticsHostedService> logger)
    {
        _tracing = tracing;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        using var activity = _tracing.StartDiagnosticActivity("langfuse.test");
        activity?.SetTag("diagnostic", "startup");
        activity?.SetTag("logPayloads", _tracing.EffectiveLogPayloads);
        _logger.LogInformation("Langfuse diagnostics activity emitted (development only).");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

}

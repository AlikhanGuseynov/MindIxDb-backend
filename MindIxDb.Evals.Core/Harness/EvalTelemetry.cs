using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using MindIxDb.Infrastructure.Observability;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Подключает экспорт трасс агента в Langfuse (OTLP) — так же, как боевое приложение.
/// Включается только если в конфиге Langfuse.Enabled=true и заданы PublicKey/SecretKey.
/// Без этого спаны LangfuseTracing создаются, но никуда не уезжают.
/// </summary>
public static class EvalTelemetry
{
    public static bool AddLangfuseExport(IServiceCollection services, IConfiguration config, string serviceName)
    {
        var options = config.GetSection("Langfuse").Get<LangfuseOptions>() ?? new LangfuseOptions();

        if (!options.Enabled || !options.HasCredentials() || string.IsNullOrWhiteSpace(options.Host))
        {
            Console.WriteLine("Langfuse export: OFF (нужны Langfuse:Enabled=true + PublicKey/SecretKey).");
            return false;
        }

        var authValue = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.PublicKey}:{options.SecretKey}"));
        var endpoint = new Uri($"{options.Host.TrimEnd('/')}/api/public/otel/v1/traces");

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing.SetSampler(new AlwaysOnSampler());
                tracing.AddSource(LangfuseTracing.ActivitySourceName);
                tracing.AddOtlpExporter(exporter =>
                {
                    exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
                    exporter.Endpoint = endpoint;
                    exporter.Headers = $"Authorization=Basic {authValue}";
                });
            });

        Console.WriteLine($"Langfuse export: ON → {endpoint}");
        return true;
    }
}

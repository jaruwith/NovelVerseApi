using System.Diagnostics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace NovelVerse.Api.Observability;

public static class DeploymentObservabilityExtensions
{
    private const string ConnectionStringName = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    public static IServiceCollection AddDeploymentObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>("Observability:Enabled"))
            return services;

        var connectionString = configuration[ConnectionStringName];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddHostedService<MissingTelemetryConfigurationReporter>();
            return services;
        }

        var samplingRatio = configuration.GetValue<double?>("Observability:SamplingRatio") ?? 0.1;
        if (samplingRatio is < 0.01 or > 1)
            throw new InvalidOperationException("Observability:SamplingRatio must be between 0.01 and 1.");

        // Processor order is security-sensitive: OpenTelemetry invokes processors
        // in registration order, so privacy removal must precede the exporter.
        services.ConfigureOpenTelemetryTracerProvider((_, traces) => traces
            .AddNpgsql()
            .AddProcessor(new TelemetryPrivacyProcessor()));
        services.ConfigureOpenTelemetryMeterProvider((_, metrics) => metrics
            .AddMeter("NovelVerse.Notifications")
            .AddMeter("Npgsql"));
        services.AddOpenTelemetry().UseAzureMonitor(options =>
        {
            options.ConnectionString = connectionString;
            options.SamplingRatio = (float)samplingRatio;
            options.EnableTraceBasedLogsSampler = true;
        });
        services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.RecordException = false);
        return services;
    }
}

internal sealed class MissingTelemetryConfigurationReporter(
    ILogger<MissingTelemetryConfigurationReporter> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "Observability is enabled but its exporter destination is unavailable. " +
            "Application health remains independent; the deployment telemetry gate must remain failed.");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class TelemetryPrivacyProcessor : BaseProcessor<Activity>
{
    private static readonly string[] RemovedTags =
    [
        "db.query.text",
        "db.statement",
        "http.url",
        "url.full",
        "url.query"
    ];

    public override void OnEnd(Activity activity)
    {
        foreach (var tag in RemovedTags)
            activity.SetTag(tag, null);
    }
}

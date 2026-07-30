using Switchyard.Worker;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);
var connectionString = builder.Configuration["DATABASE_URL"] ?? throw new InvalidOperationException("DATABASE_URL is required.");
builder.Services.AddSingleton(NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IConfigurationPublisher, RedisConfigurationPublisher>();
builder.Services.AddSingleton<RolloutProcessor>();
builder.Services.AddSingleton<OutboxPublisher>();
builder.Services.AddHostedService<Worker>();
var otlpEnabled = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
builder.Logging.AddOpenTelemetry(logging => { logging.IncludeScopes = true; logging.IncludeFormattedMessage = true; if (otlpEnabled) logging.AddOtlpExporter(); });
builder.Services.AddOpenTelemetry().ConfigureResource(resource => resource.AddService("switchyard-worker"))
    .WithTracing(tracing => { tracing.AddSource(WorkerTelemetry.SourceName).AddSource("Npgsql"); if (otlpEnabled) tracing.AddOtlpExporter(); })
    .WithMetrics(metrics => { metrics.AddMeter(WorkerTelemetry.SourceName).AddRuntimeInstrumentation(); if (otlpEnabled) metrics.AddOtlpExporter(); });
await builder.Build().RunAsync();

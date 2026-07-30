using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Switchyard.Api;

public static class SwitchyardTelemetry
{
    public const string SourceName = "Switchyard.Api";
    public static readonly ActivitySource ActivitySource = new(SourceName);
    public static readonly Meter Meter = new(SourceName);
    private static readonly Counter<long> Evaluations = Meter.CreateCounter<long>("switchyard.evaluations");
    private static readonly Counter<long> EvaluationErrors = Meter.CreateCounter<long>("switchyard.evaluation.errors");
    private static readonly Histogram<double> EvaluationDuration = Meter.CreateHistogram<double>("switchyard.evaluation.duration", "ms");
    private static readonly Counter<long> CacheLookups = Meter.CreateCounter<long>("switchyard.cache.lookups");
    private static readonly UpDownCounter<long> SseConnections = Meter.CreateUpDownCounter<long>("switchyard.sse.connections");
    private static readonly Histogram<double> PropagationDelay = Meter.CreateHistogram<double>("switchyard.configuration.propagation", "ms");
    private static readonly Counter<long> TelemetryDropped = Meter.CreateCounter<long>("switchyard.telemetry.dropped");

    public static void Evaluation(string flagKey, string reason, double durationMs, CacheDisposition cache)
    {
        TagList tags = new() { { "flag.key", flagKey }, { "reason", reason } };
        Evaluations.Add(1, tags);
        TagList flagTag = new() { { "flag.key", flagKey } }; EvaluationDuration.Record(durationMs, flagTag);
        TagList cacheTag = new() { { "disposition", cache.ToString().ToLowerInvariant() } }; CacheLookups.Add(1, cacheTag);
    }
    public static void EvaluationError(string code) { TagList tags = new() { { "code", code } }; EvaluationErrors.Add(1, tags); }
    public static void Connection(long delta) => SseConnections.Add(delta);
    public static void Propagation(TimeSpan delay) => PropagationDelay.Record(Math.Max(0, delay.TotalMilliseconds));
    public static void Dropped() => TelemetryDropped.Add(1);
}

public sealed class AnalyticsRetentionService(IServiceScopeFactory scopeFactory, IConfiguration configuration, TimeProvider clock, ILogger<AnalyticsRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retentionDays = Math.Clamp(configuration.GetValue("Analytics:RetentionDays", 30), 1, 365);
        await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Analytics:InitialDelaySeconds", 60), 1, 3600)), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var cutoff = clock.GetUtcNow().AddDays(-retentionDays);
                var deleted = await db.EvaluationEvents.Where(x => x.OccurredAt < cutoff).ExecuteDeleteAsync(stoppingToken);
                if (deleted > 0) logger.LogInformation("Deleted {Count} evaluation events older than {Cutoff}.", deleted, cutoff);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested) { logger.LogError(exception, "Evaluation retention cycle failed."); }
            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }
}

public static class ObservabilityEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/organizations/{organizationId:guid}/metrics", Metrics);
    }

    private static async Task<IResult> Metrics(Guid organizationId, int? hours, HttpContext context, AppDbContext db, TimeProvider clock)
    {
        var membership = await Program.MembershipFor(context, db, organizationId); if (membership is null) return Program.NotFound();
        var windowHours = Math.Clamp(hours ?? 24, 1, 168); var since = clock.GetUtcNow().AddHours(-windowHours);
        var evaluations = await db.EvaluationEvents.AsNoTracking().Where(x => x.OrganizationId == organizationId && x.OccurredAt >= since)
            .Select(x => new { x.FeatureFlagId, x.FlagKey, x.DurationMs, x.Reason, x.Error, x.OccurredAt }).ToListAsync();
        var durations = evaluations.Select(x => x.DurationMs).Order().ToArray();
        var byFlag = evaluations.GroupBy(x => new { x.FeatureFlagId, x.FlagKey }).Select(group => new
        {
            flagId = group.Key.FeatureFlagId,
            flagKey = group.Key.FlagKey,
            evaluations = group.LongCount(),
            averageLatencyMs = Math.Round(group.Average(x => x.DurationMs), 2),
            targetingMatches = group.LongCount(x => x.Reason == "TARGETING_MATCH"),
            lastEvaluatedAt = group.Max(x => x.OccurredAt)
        }).OrderByDescending(x => x.evaluations).Take(50).ToArray();
        var configurationChanges = await db.AuditEvents.CountAsync(x => x.OrganizationId == organizationId && x.OccurredAt >= since && (x.ResourceType == "feature_flag" || x.ResourceType == "rollout"));
        var activeRollouts = await db.Rollouts.CountAsync(x => x.OrganizationId == organizationId && (x.Status == RolloutStatus.Scheduled || x.Status == RolloutStatus.Running));
        return Results.Ok(new
        {
            windowHours,
            generatedAt = clock.GetUtcNow(),
            evaluations = evaluations.LongCount(),
            errors = evaluations.LongCount(x => x.Error),
            p50LatencyMs = Percentile(durations, 0.50),
            p95LatencyMs = Percentile(durations, 0.95),
            configurationChanges,
            activeRollouts,
            byFlag,
            errorSource = "Persisted evaluation events; rejected requests are exposed by switchyard_evaluation_errors_total"
        });
    }
    private static double Percentile(double[] values, double percentile) => values.Length == 0 ? 0 : Math.Round(values[(int)Math.Ceiling(percentile * values.Length) - 1], 2);
}

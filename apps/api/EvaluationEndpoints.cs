using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Switchyard.Api;

public static class EvaluationEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/sdk/evaluate", Evaluate).RequireRateLimiting("evaluation");
        app.MapGet("/api/sdk/stream", Stream).RequireRateLimiting("evaluation");
    }

    private static async Task<IResult> Evaluate(EvaluationRequest request, HttpContext context, IConfiguration configuration, ISdkKeyAuthenticationCache keyCache, IFlagConfigurationCache cache, IEvaluationTelemetry telemetry, ILoggerFactory loggerFactory)
    {
        var started = Stopwatch.GetTimestamp();
        using var activity = SwitchyardTelemetry.ActivitySource.StartActivity("flag.evaluate", ActivityKind.Internal);
        var key = await Authenticate(context, configuration, keyCache);
        if (key is null) { SwitchyardTelemetry.EvaluationError("invalid_sdk_key"); return Results.Problem(statusCode: 401, title: "Invalid SDK key."); }

        var flagKey = request.FlagKey?.Trim();
        if (string.IsNullOrWhiteSpace(flagKey) || flagKey.Length > 120) { SwitchyardTelemetry.EvaluationError("invalid_flag_key"); return Results.Problem(statusCode: 400, title: "A valid flag key is required."); }
        var normalizedContext = EvaluationRules.NormalizeContext(request.Context, out var contextError);
        if (normalizedContext is null) { SwitchyardTelemetry.EvaluationError("invalid_context"); return Results.Problem(statusCode: 400, title: "Invalid evaluation context.", detail: contextError); }
        var lookup = await cache.Get(key.EnvironmentId, context.RequestAborted);
        if (lookup is null || !lookup.Configuration.Flags.TryGetValue(flagKey, out var flag)) { SwitchyardTelemetry.EvaluationError("flag_not_found"); return Results.Problem(statusCode: 404, title: "Flag not found."); }

        var result = EvaluationRules.Evaluate(flag, normalizedContext, key.EnvironmentId);
        context.Response.Headers["X-Switchyard-Cache"] = lookup.Disposition switch { CacheDisposition.Hit => "hit", CacheDisposition.Miss => "miss", _ => "stale" };
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        activity?.SetTag("switchyard.flag.key", flag.Key); activity?.SetTag("switchyard.environment.id", key.EnvironmentId); activity?.SetTag("switchyard.reason", result.Reason);
        SwitchyardTelemetry.Evaluation(flag.Key, result.Reason, elapsed, lookup.Disposition);
        try
        {
            _ = telemetry.TryEnqueue(new EvaluationEvent
            {
                OrganizationId = lookup.Configuration.OrganizationId,
                ProjectId = lookup.Configuration.ProjectId,
                EnvironmentId = lookup.Configuration.EnvironmentId,
                FeatureFlagId = flag.Id,
                FlagKey = flag.Key,
                Version = result.Version,
                Variant = result.Variant,
                Reason = result.Reason,
                DurationMs = elapsed
            });
        }
        catch (Exception exception) { loggerFactory.CreateLogger("Switchyard.Evaluation").LogError(exception, "Evaluation telemetry enqueue failed; response delivery continues."); }
        return Results.Ok(new EvaluationResponse(flag.Key, result.Value, result.Variant, result.Reason, result.Version));
    }

    private static async Task Stream(HttpContext context, IConfiguration configuration, ISdkKeyAuthenticationCache keyCache, IConfigurationChangeHub changes)
    {
        var key = await Authenticate(context, configuration, keyCache);
        if (key is null) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; await context.Response.WriteAsJsonAsync(new { title = "Invalid SDK key." }); return; }
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache, no-transform";
        context.Response.Headers.Append("X-Accel-Buffering", "no");
        await using var subscription = changes.Subscribe(key.EnvironmentId);
        SwitchyardTelemetry.Connection(1);
        try
        {
            await context.Response.WriteAsync("event: ready\ndata: {}\n\n", context.RequestAborted);
            await context.Response.Body.FlushAsync(context.RequestAborted);
            while (!context.RequestAborted.IsCancellationRequested)
            {
                var available = subscription.Reader.WaitToReadAsync(context.RequestAborted).AsTask();
                var heartbeat = Task.Delay(TimeSpan.FromSeconds(15), context.RequestAborted);
                if (await Task.WhenAny(available, heartbeat) == heartbeat)
                {
                    await context.Response.WriteAsync(": heartbeat\n\n", context.RequestAborted);
                }
                else
                {
                    while (subscription.Reader.TryRead(out var change))
                    {
                        var data = JsonSerializer.Serialize(new { environmentId = change.EnvironmentId, changedAt = change.ChangedAt });
                        await context.Response.WriteAsync($"event: configuration\ndata: {data}\n\n", context.RequestAborted);
                    }
                }
                await context.Response.Body.FlushAsync(context.RequestAborted);
            }
        }
        finally { SwitchyardTelemetry.Connection(-1); }
    }

    private static async Task<SdkKeyScope?> Authenticate(HttpContext context, IConfiguration configuration, ISdkKeyAuthenticationCache keyCache)
    {
        var secret = BearerToken(context) ?? context.Request.Headers["X-Switchyard-Key"].ToString();
        var prefix = ApiKeySecurity.Prefix(secret);
        return prefix is null ? null : await keyCache.Authenticate(prefix, ApiKeySecurity.Hash(secret, configuration), context.RequestAborted);
    }

    private static string? BearerToken(HttpContext context)
    {
        var authorization = context.Request.Headers.Authorization.ToString();
        return authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization[7..].Trim() : null;
    }
}

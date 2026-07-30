using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Switchyard.Api;

public static class RolloutEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/flags/{flagId:guid}/environments/{environmentId:guid}/rollouts", List);
        app.MapPost("/api/flags/{flagId:guid}/environments/{environmentId:guid}/rollouts", Create);
        app.MapPost("/api/rollouts/{rolloutId:guid}/cancel", Cancel);
        app.MapPost("/api/rollouts/{rolloutId:guid}/rollback", Rollback);
    }

    private static async Task<IResult> List(Guid flagId, Guid environmentId, HttpContext context, AppDbContext db)
    {
        var membership = await Scope(context, db, flagId, environmentId); if (membership is null) return Program.NotFound();
        var items = await db.Rollouts.AsNoTracking().Where(x => x.OrganizationId == membership.OrganizationId && x.FeatureFlagId == flagId && x.EnvironmentId == environmentId)
            .OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync();
        return Results.Ok(items.Select(Response));
    }

    private static async Task<IResult> Create(Guid flagId, Guid environmentId, RolloutRequest request, HttpContext context, AppDbContext db, TimeProvider clock)
    {
        var membership = await Scope(context, db, flagId, environmentId); if (membership is null) return Program.NotFound();
        if (!CanWrite(membership.Role)) return Program.Forbidden();
        if (!Enum.TryParse<RolloutMode>(request.Mode, true, out var mode)) return Program.Validation("Mode must be immediate, percentage, scheduled, or gradual.");
        var state = await db.FlagEnvironmentStates.Include(x => x.FeatureFlag).SingleAsync(x => x.FeatureFlagId == flagId && x.EnvironmentId == environmentId);
        if (state.CurrentVersion != request.ExpectedVersion) return Conflict("The flag changed after it was loaded. Refresh and retry with the current version.");
        if (!ValueMatches(state.FeatureFlag.Type, request.Value)) return Program.Validation($"Value does not match flag type {state.FeatureFlag.Type.ToString().ToLowerInvariant()}.");
        if (await db.Rollouts.AnyAsync(x => x.FeatureFlagId == flagId && x.EnvironmentId == environmentId && (x.Status == RolloutStatus.Scheduled || x.Status == RolloutStatus.Running)))
            return Conflict("This flag environment already has an active rollout.");

        var now = clock.GetUtcNow();
        var start = mode is RolloutMode.Immediate or RolloutMode.Percentage ? now : request.StartAt?.ToUniversalTime() ?? now;
        if (start < now.AddMinutes(-1)) return Program.Validation("startAt cannot be more than one minute in the past.");
        decimal target; decimal step; int? interval = null;
        switch (mode)
        {
            case RolloutMode.Percentage:
                if (!request.Enabled) return Program.Validation("Percentage rollouts require the flag to be enabled; use the target value to represent the off variant.");
                target = request.TargetPercentage ?? -1; step = target;
                if (target is < 0 or > 100) return Program.Validation("A percentage rollout requires targetPercentage between 0 and 100.");
                break;
            case RolloutMode.Gradual:
                if (!request.Enabled) return Program.Validation("Gradual rollouts require the flag to be enabled; use the target value to represent the off variant.");
                target = request.TargetPercentage ?? 100; step = request.StepPercentage ?? 0; interval = request.StepIntervalSeconds;
                if (target is <= 0 or > 100 || step is <= 0 or > 100 || step > target) return Program.Validation("Gradual percentages must be greater than zero, at most 100, and stepPercentage cannot exceed the target.");
                if (interval is < 1 or > 86_400) return Program.Validation("stepIntervalSeconds must be between 1 and 86,400.");
                break;
            default: target = 100; step = 100; break;
        }

        var rollout = new Rollout
        {
            OrganizationId = membership.OrganizationId,
            FeatureFlagId = flagId,
            EnvironmentId = environmentId,
            ActorUserId = membership.UserId,
            Mode = mode,
            StartingVersion = state.CurrentVersion,
            TargetEnabled = request.Enabled,
            TargetValueJson = request.Value.GetRawText(),
            BaseRulesJson = state.RulesJson,
            TargetPercentage = target,
            StepPercentage = step,
            StepIntervalSeconds = interval,
            StartAtUtc = start,
            NextStepAtUtc = start,
            Reason = CleanReason(request.Reason)
        };
        db.Rollouts.Add(rollout);
        db.AuditEvents.Add(new AuditEvent { OrganizationId = membership.OrganizationId, ActorUserId = membership.UserId, Action = "rollout.created", ResourceType = "rollout", ResourceId = rollout.Id, EnvironmentId = environmentId, Reason = rollout.Reason, DiffJson = JsonSerializer.Serialize(new { rollout.Mode, rollout.StartAtUtc, rollout.TargetPercentage, rollout.StepPercentage, rollout.StepIntervalSeconds, rollout.TargetEnabled, targetValue = request.Value, expectedVersion = request.ExpectedVersion }) });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict("This flag environment already has an active rollout. Refresh and retry.");
        }
        return Results.Accepted($"/api/flags/{flagId}/environments/{environmentId}/rollouts", Response(rollout));
    }

    private static async Task<IResult> Cancel(Guid rolloutId, RolloutRevisionRequest request, HttpContext context, AppDbContext db, TimeProvider clock)
    {
        var rollout = await AuthorizedRollout(context, db, rolloutId); if (rollout is null) return Program.NotFound();
        var membership = await Program.MembershipFor(context, db, rollout.OrganizationId); if (membership is null) return Program.NotFound();
        if (!CanWrite(membership.Role)) return Program.Forbidden();
        if (rollout.Revision != request.ExpectedRevision) return Conflict("The rollout changed after it was loaded. Refresh and retry.");
        if (rollout.Status is not (RolloutStatus.Scheduled or RolloutStatus.Running)) return Conflict("Only an active rollout can be cancelled.");
        rollout.Status = RolloutStatus.Cancelled; rollout.CancelledAt = clock.GetUtcNow(); rollout.NextStepAtUtc = null; rollout.UpdatedAt = rollout.CancelledAt.Value; rollout.Revision++;
        db.AuditEvents.Add(new AuditEvent { OrganizationId = rollout.OrganizationId, ActorUserId = membership.UserId, Action = "rollout.cancelled", ResourceType = "rollout", ResourceId = rollout.Id, EnvironmentId = rollout.EnvironmentId, Reason = CleanReason(request.Reason), DiffJson = JsonSerializer.Serialize(new { status = "cancelled", rollout.Revision }) });
        await db.SaveChangesAsync(); return Results.Ok(Response(rollout));
    }

    private static async Task<IResult> Rollback(Guid rolloutId, RolloutRevisionRequest request, HttpContext context, AppDbContext db, TimeProvider clock)
    {
        var rollout = await AuthorizedRollout(context, db, rolloutId); if (rollout is null) return Program.NotFound();
        var membership = await Program.MembershipFor(context, db, rollout.OrganizationId); if (membership is null) return Program.NotFound();
        if (!CanWrite(membership.Role)) return Program.Forbidden();
        if (rollout.Revision != request.ExpectedRevision) return Conflict("The rollout changed after it was loaded. Refresh and retry.");
        var source = await db.FlagVersions.AsNoTracking().SingleOrDefaultAsync(x => x.FeatureFlagId == rollout.FeatureFlagId && x.EnvironmentId == rollout.EnvironmentId && x.Version == rollout.StartingVersion);
        if (source is null) return Conflict("The rollout starting version is unavailable.");
        var state = await db.FlagEnvironmentStates.SingleAsync(x => x.FeatureFlagId == rollout.FeatureFlagId && x.EnvironmentId == rollout.EnvironmentId);
        var now = clock.GetUtcNow(); var nextVersion = state.CurrentVersion + 1;
        var diff = new { rolloutId = rollout.Id, restoredFrom = rollout.StartingVersion, beforeVersion = state.CurrentVersion, afterVersion = nextVersion };
        state.Enabled = source.Enabled; state.ValueJson = source.ValueJson; state.RulesJson = source.RulesJson; state.CurrentVersion = nextVersion; state.UpdatedAt = now;
        db.FlagVersions.Add(new FlagVersion { FeatureFlagId = rollout.FeatureFlagId, EnvironmentId = rollout.EnvironmentId, Version = nextVersion, Enabled = source.Enabled, ValueJson = source.ValueJson, RulesJson = source.RulesJson, ActorUserId = membership.UserId, Reason = CleanReason(request.Reason) ?? "Rollout rollback", DiffJson = JsonSerializer.Serialize(diff), CreatedAt = now });
        rollout.Status = RolloutStatus.RolledBack; rollout.NextStepAtUtc = null; rollout.CompletedAt = now; rollout.UpdatedAt = now; rollout.Revision++;
        db.AuditEvents.Add(new AuditEvent { OrganizationId = rollout.OrganizationId, ActorUserId = membership.UserId, Action = "rollout.rolled_back", ResourceType = "rollout", ResourceId = rollout.Id, EnvironmentId = rollout.EnvironmentId, Reason = CleanReason(request.Reason), DiffJson = JsonSerializer.Serialize(diff), OccurredAt = now });
        db.OutboxMessages.Add(new OutboxMessage { Type = "flag.configuration.updated", PayloadJson = JsonSerializer.Serialize(new { flagId = rollout.FeatureFlagId, environmentId = rollout.EnvironmentId, version = nextVersion }), OccurredAt = now });
        await db.SaveChangesAsync(); Invalidate(context, rollout.EnvironmentId);
        return Results.Ok(Response(rollout));
    }

    private static async Task<Rollout?> AuthorizedRollout(HttpContext context, AppDbContext db, Guid rolloutId)
    {
        var user = await Program.CurrentUser(context, db); if (user is null) return null;
        return await db.Rollouts.SingleOrDefaultAsync(x => x.Id == rolloutId && db.Memberships.Any(m => m.OrganizationId == x.OrganizationId && m.UserId == user.Id));
    }
    private static async Task<RolloutScope?> Scope(HttpContext context, AppDbContext db, Guid flagId, Guid environmentId)
    {
        var user = await Program.CurrentUser(context, db); if (user is null) return null;
        return await (from flag in db.FeatureFlags.AsNoTracking() join environment in db.ProjectEnvironments.AsNoTracking() on flag.ProjectId equals environment.ProjectId join membership in db.Memberships.AsNoTracking() on flag.Project.OrganizationId equals membership.OrganizationId where flag.Id == flagId && environment.Id == environmentId && membership.UserId == user.Id select new RolloutScope(flag.Project.OrganizationId, user.Id, membership.Role)).SingleOrDefaultAsync();
    }
    private static bool ValueMatches(FlagType type, JsonElement value) => type switch { FlagType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False, FlagType.String => value.ValueKind == JsonValueKind.String, FlagType.Number => value.ValueKind == JsonValueKind.Number, FlagType.Json => value.ValueKind is JsonValueKind.Array or JsonValueKind.Object, _ => false };
    private static bool CanWrite(MembershipRole role) => role is MembershipRole.Owner or MembershipRole.Admin or MembershipRole.Developer;
    private static string? CleanReason(string? reason) => string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()[..Math.Min(reason.Trim().Length, 500)];
    private static object Response(Rollout rollout) => new { rollout.Id, rollout.FeatureFlagId, rollout.EnvironmentId, mode = rollout.Mode.ToString().ToLowerInvariant(), status = rollout.Status.ToString().ToLowerInvariant(), rollout.StartingVersion, rollout.Revision, rollout.TargetEnabled, targetValue = JsonElementFrom(rollout.TargetValueJson), rollout.CurrentPercentage, rollout.TargetPercentage, rollout.StepPercentage, rollout.StepIntervalSeconds, rollout.StartAtUtc, rollout.NextStepAtUtc, rollout.Reason, rollout.LastError, rollout.CreatedAt, rollout.UpdatedAt, rollout.CompletedAt, rollout.CancelledAt };
    private static JsonElement JsonElementFrom(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static IResult Conflict(string detail) => Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Concurrency conflict.", detail: detail);
    private static void Invalidate(HttpContext context, Guid environmentId)
    {
        context.RequestServices.GetRequiredService<IFlagConfigurationCache>().Invalidate(environmentId);
        context.RequestServices.GetRequiredService<ISdkKeyAuthenticationCache>().InvalidateEnvironment(environmentId);
        context.RequestServices.GetRequiredService<IConfigurationChangeHub>().Publish(environmentId);
    }
    private sealed record RolloutScope(Guid OrganizationId, Guid UserId, MembershipRole Role);
}

public sealed record RolloutRequest(string? Mode, bool Enabled, JsonElement Value, int ExpectedVersion, DateTimeOffset? StartAt, decimal? TargetPercentage, decimal? StepPercentage, int? StepIntervalSeconds, string? Reason);
public sealed record RolloutRevisionRequest(long ExpectedRevision, string? Reason);

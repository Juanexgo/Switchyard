using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Switchyard.Api;

public static partial class FeatureManagementEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/organizations/{organizationId:guid}/projects", ListProjects);
        app.MapPost("/api/organizations/{organizationId:guid}/projects", CreateProject);
        app.MapGet("/api/projects/{projectId:guid}", GetProject);
        app.MapPatch("/api/projects/{projectId:guid}", UpdateProject);
        app.MapGet("/api/projects/{projectId:guid}/environments", ListEnvironments);
        app.MapPatch("/api/environments/{environmentId:guid}", UpdateEnvironment);

        app.MapGet("/api/environments/{environmentId:guid}/api-keys", ListApiKeys);
        app.MapPost("/api/environments/{environmentId:guid}/api-keys", CreateApiKey);
        app.MapPost("/api/environments/{environmentId:guid}/api-keys/{apiKeyId:guid}/rotate", RotateApiKey);
        app.MapDelete("/api/environments/{environmentId:guid}/api-keys/{apiKeyId:guid}", RevokeApiKey);

        app.MapGet("/api/projects/{projectId:guid}/flags", ListFlags);
        app.MapPost("/api/projects/{projectId:guid}/flags", CreateFlag);
        app.MapGet("/api/flags/{flagId:guid}", GetFlag);
        app.MapPatch("/api/flags/{flagId:guid}", UpdateFlag);
        app.MapPatch("/api/flags/{flagId:guid}/environments/{environmentId:guid}", UpdateFlagEnvironment);
        app.MapGet("/api/flags/{flagId:guid}/versions", ListVersions);
        app.MapGet("/api/flags/{flagId:guid}/versions/compare", CompareVersions);
        app.MapPost("/api/flags/{flagId:guid}/versions/{versionId:guid}/restore", RestoreVersion);
        app.MapGet("/api/organizations/{organizationId:guid}/audit", ListAudit);
    }

    private static async Task<IResult> ListProjects(Guid organizationId, HttpContext context, AppDbContext db)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        var projects = await db.Projects.AsNoTracking().Where(x => x.OrganizationId == organizationId)
            .OrderBy(x => x.Name).Select(x => new
            {
                x.Id,
                x.OrganizationId,
                x.Name,
                x.Key,
                x.Description,
                status = x.Status.ToString().ToLower(),
                role = membership.Role.ToString().ToLower(),
                environments = x.Environments.OrderBy(environment => environment.SortOrder).Select(environment => new
                {
                    environment.Id,
                    environment.Name,
                    environment.Key,
                    status = environment.Status.ToString().ToLower(),
                    environment.SortOrder
                }),
                x.CreatedAt
            }).ToListAsync();
        return Results.Ok(projects);
    }

    private static async Task<IResult> CreateProject(Guid organizationId, ProjectRequest request, HttpContext context, AppDbContext db)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (!CanManageProject(membership.Role)) return Program.Forbidden();
        var name = request.Name?.Trim(); var key = request.Key?.Trim().ToLowerInvariant(); var description = request.Description?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || string.IsNullOrWhiteSpace(key) || !KeyRegex().IsMatch(key) || description.Length > 1000)
            return Program.Validation("A name, lowercase key, and description of at most 1,000 characters are required.");
        if (await db.Projects.AnyAsync(x => x.OrganizationId == organizationId && x.Key == key)) return Results.Conflict(new { title = "That project key already exists." });
        var project = new Project { OrganizationId = organizationId, Name = name, Key = key, Description = description };
        project.Environments.AddRange(
            new ProjectEnvironment { Name = "Development", Key = "development", SortOrder = 10 },
            new ProjectEnvironment { Name = "Staging", Key = "staging", SortOrder = 20 },
            new ProjectEnvironment { Name = "Production", Key = "production", SortOrder = 30 });
        db.Projects.Add(project);
        AddAudit(db, organizationId, membership.UserId, "project.created", "project", project.Id, null, new { after = new { project.Name, project.Key, project.Description } });
        AddOutbox(db, "project.created", new { project.Id, project.OrganizationId });
        await db.SaveChangesAsync();
        return Results.Created($"/api/projects/{project.Id}", ProjectResponse(project, membership.Role));
    }

    private static async Task<IResult> GetProject(Guid projectId, HttpContext context, AppDbContext db)
    {
        var scope = await ProjectScope(context, db, projectId); if (scope is null) return Program.NotFound();
        var project = await db.Projects.AsNoTracking().Include(x => x.Environments).SingleAsync(x => x.Id == projectId && x.OrganizationId == scope.OrganizationId);
        return Results.Ok(ProjectResponse(project, scope.Role));
    }

    private static async Task<IResult> UpdateProject(Guid projectId, ProjectUpdateRequest request, HttpContext context, AppDbContext db)
    {
        var scope = await ProjectScope(context, db, projectId); if (scope is null) return Program.NotFound();
        if (!CanManageProject(scope.Role)) return Program.Forbidden();
        var project = await db.Projects.Include(x => x.Environments).SingleAsync(x => x.Id == projectId && x.OrganizationId == scope.OrganizationId);
        var before = new { project.Name, project.Description, Status = project.Status.ToString().ToLower() };
        if (request.Name is not null) { var name = request.Name.Trim(); if (name.Length is 0 or > 120) return Program.Validation("Project name must contain 1–120 characters."); project.Name = name; }
        if (request.Description is not null) { var description = request.Description.Trim(); if (description.Length > 1000) return Program.Validation("Description is too long."); project.Description = description; }
        if (request.Status is not null)
        {
            if (!Enum.TryParse<RecordStatus>(request.Status, true, out var status)) return Program.Validation("Unknown project status.");
            project.Status = status;
        }
        AddAudit(db, scope.OrganizationId, scope.UserId, "project.updated", "project", project.Id, null, new { before, after = new { project.Name, project.Description, Status = project.Status.ToString().ToLower() } });
        AddOutbox(db, "project.updated", new { project.Id, project.OrganizationId });
        foreach (var environment in project.Environments) AddOutbox(db, "flag.configuration.updated", new { environmentId = environment.Id, project.Id });
        await db.SaveChangesAsync(); Invalidate(context, project.Environments.Select(x => x.Id)); return Results.Ok(ProjectResponse(project, scope.Role));
    }

    private static async Task<IResult> ListEnvironments(Guid projectId, HttpContext context, AppDbContext db)
    {
        var scope = await ProjectScope(context, db, projectId); if (scope is null) return Program.NotFound();
        var environments = await db.ProjectEnvironments.AsNoTracking().Where(x => x.ProjectId == projectId).OrderBy(x => x.SortOrder)
            .Select(x => new { x.Id, x.Name, x.Key, status = x.Status.ToString().ToLower(), x.SortOrder }).ToListAsync();
        return Results.Ok(environments);
    }

    private static async Task<IResult> UpdateEnvironment(Guid environmentId, EnvironmentUpdateRequest request, HttpContext context, AppDbContext db)
    {
        var scope = await EnvironmentScope(context, db, environmentId); if (scope is null) return Program.NotFound();
        if (!CanManageProject(scope.Role)) return Program.Forbidden();
        var environment = await db.ProjectEnvironments.SingleAsync(x => x.Id == environmentId && x.Project.OrganizationId == scope.OrganizationId);
        var before = new { environment.Name, Status = environment.Status.ToString().ToLower() };
        if (request.Name is not null) { var name = request.Name.Trim(); if (name.Length is 0 or > 80) return Program.Validation("Environment name must contain 1–80 characters."); environment.Name = name; }
        if (request.Status is not null)
        {
            if (!Enum.TryParse<RecordStatus>(request.Status, true, out var status)) return Program.Validation("Unknown environment status.");
            environment.Status = status;
        }
        AddAudit(db, scope.OrganizationId, scope.UserId, "environment.updated", "environment", environment.Id, environment.Id, new { before, after = new { environment.Name, Status = environment.Status.ToString().ToLower() } });
        AddOutbox(db, "environment.updated", new { environment.Id, environment.ProjectId });
        AddOutbox(db, "flag.configuration.updated", new { environmentId = environment.Id, environment.ProjectId });
        await db.SaveChangesAsync(); Invalidate(context, [environment.Id]); return Results.Ok(new { environment.Id, environment.Name, environment.Key, status = environment.Status.ToString().ToLower() });
    }

    private static async Task<IResult> ListApiKeys(Guid environmentId, HttpContext context, AppDbContext db)
    {
        var scope = await EnvironmentScope(context, db, environmentId); if (scope is null) return Program.NotFound();
        if (!CanManageProject(scope.Role)) return Program.Forbidden();
        var keys = await db.ApiKeys.AsNoTracking().Where(x => x.EnvironmentId == environmentId).OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.Name, x.Prefix, x.CreatedAt, x.LastUsedAt, x.RevokedAt }).ToListAsync();
        return Results.Ok(keys);
    }

    private static async Task<IResult> CreateApiKey(Guid environmentId, ApiKeyRequest request, HttpContext context, AppDbContext db, IConfiguration configuration)
    {
        var scope = await EnvironmentScope(context, db, environmentId); if (scope is null) return Program.NotFound();
        if (!CanManageProject(scope.Role)) return Program.Forbidden();
        var name = request.Name?.Trim(); if (string.IsNullOrWhiteSpace(name) || name.Length > 120) return Program.Validation("API key name must contain 1–120 characters.");
        var created = NewApiKey(environmentId, name, scope.UserId, configuration);
        db.ApiKeys.Add(created.Entity);
        AddAudit(db, scope.OrganizationId, scope.UserId, "api_key.created", "api_key", created.Entity.Id, environmentId, new { after = new { created.Entity.Name, created.Entity.Prefix } });
        await db.SaveChangesAsync();
        return Results.Created($"/api/environments/{environmentId}/api-keys/{created.Entity.Id}", new { created.Entity.Id, created.Entity.Name, created.Entity.Prefix, secret = created.Secret, created.Entity.CreatedAt });
    }

    private static async Task<IResult> RotateApiKey(Guid environmentId, Guid apiKeyId, HttpContext context, AppDbContext db, IConfiguration configuration)
    {
        var scope = await EnvironmentScope(context, db, environmentId); if (scope is null) return Program.NotFound();
        if (!CanManageProject(scope.Role)) return Program.Forbidden();
        var old = await db.ApiKeys.SingleOrDefaultAsync(x => x.Id == apiKeyId && x.EnvironmentId == environmentId); if (old is null) return Program.NotFound();
        if (old.RevokedAt is not null) return Results.Conflict(new { title = "Revoked keys cannot be rotated." });
        old.RevokedAt = DateTimeOffset.UtcNow;
        var created = NewApiKey(environmentId, old.Name, scope.UserId, configuration); db.ApiKeys.Add(created.Entity);
        AddAudit(db, scope.OrganizationId, scope.UserId, "api_key.rotated", "api_key", old.Id, environmentId, new { revoked = old.Prefix, created = created.Entity.Prefix });
        await db.SaveChangesAsync(); InvalidateKey(context, old.SecretHash);
        return Results.Ok(new { created.Entity.Id, created.Entity.Name, created.Entity.Prefix, secret = created.Secret, created.Entity.CreatedAt });
    }

    private static async Task<IResult> RevokeApiKey(Guid environmentId, Guid apiKeyId, HttpContext context, AppDbContext db)
    {
        var scope = await EnvironmentScope(context, db, environmentId); if (scope is null) return Program.NotFound();
        if (!CanManageProject(scope.Role)) return Program.Forbidden();
        var key = await db.ApiKeys.SingleOrDefaultAsync(x => x.Id == apiKeyId && x.EnvironmentId == environmentId); if (key is null) return Program.NotFound();
        if (key.RevokedAt is null) key.RevokedAt = DateTimeOffset.UtcNow;
        AddAudit(db, scope.OrganizationId, scope.UserId, "api_key.revoked", "api_key", key.Id, environmentId, new { key.Prefix, key.RevokedAt });
        await db.SaveChangesAsync(); InvalidateKey(context, key.SecretHash); return Results.NoContent();
    }

    private static async Task<IResult> ListFlags(Guid projectId, HttpContext context, AppDbContext db)
    {
        var scope = await ProjectScope(context, db, projectId); if (scope is null) return Program.NotFound();
        var flags = await db.FeatureFlags.AsNoTracking().Where(x => x.ProjectId == projectId).OrderBy(x => x.Key)
            .Select(x => new { x.Id, x.Key, x.Name, x.Description, type = x.Type.ToString().ToLower(), status = x.Status.ToString().ToLower(), x.TagsJson, x.OwnerUserId, x.CreatedAt, x.UpdatedAt }).ToListAsync();
        return Results.Ok(flags.Select(x => new { x.Id, x.Key, x.Name, x.Description, x.type, x.status, tags = Deserialize<string[]>(x.TagsJson), x.OwnerUserId, x.CreatedAt, x.UpdatedAt }));
    }

    private static async Task<IResult> CreateFlag(Guid projectId, CreateFlagRequest request, HttpContext context, AppDbContext db)
    {
        var scope = await ProjectScope(context, db, projectId); if (scope is null) return Program.NotFound();
        if (!CanWriteFlags(scope.Role)) return Program.Forbidden();
        if (!TryFlagType(request.Type, out var type)) return Program.Validation("Unknown flag type.");
        var key = request.Key?.Trim().ToLowerInvariant(); var name = request.Name?.Trim(); var description = request.Description?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key) || !FlagKeyRegex().IsMatch(key) || string.IsNullOrWhiteSpace(name) || name.Length > 160 || description.Length > 1000)
            return Program.Validation("Flag key, name, and valid description are required.");
        if (!TryValue(type, request.DefaultValue, out var valueJson, out var error)) return Program.Validation(error!);
        var tags = NormalizeTags(request.Tags); if (tags is null) return Program.Validation("Use at most 20 tags of 1–40 characters.");
        if (request.OwnerUserId is not null && !await db.Memberships.AnyAsync(x => x.OrganizationId == scope.OrganizationId && x.UserId == request.OwnerUserId)) return Program.Validation("Flag owner must belong to the organization.");
        if (await db.FeatureFlags.AnyAsync(x => x.ProjectId == projectId && x.Key == key)) return Results.Conflict(new { title = "That flag key already exists." });
        var environments = await db.ProjectEnvironments.Where(x => x.ProjectId == projectId && x.Status == RecordStatus.Active).OrderBy(x => x.SortOrder).ToListAsync();
        var flag = new FeatureFlag { ProjectId = projectId, Key = key, Name = name, Description = description, Type = type, DefaultValueJson = valueJson!, TagsJson = JsonSerializer.Serialize(tags), OwnerUserId = request.OwnerUserId ?? scope.UserId };
        foreach (var environment in environments)
        {
            flag.EnvironmentStates.Add(new FlagEnvironmentState { Environment = environment, Enabled = false, ValueJson = valueJson!, RulesJson = "[]", CurrentVersion = 1 });
            flag.Versions.Add(new FlagVersion { Environment = environment, Version = 1, Enabled = false, ValueJson = valueJson!, RulesJson = "[]", ActorUserId = scope.UserId, Reason = request.Reason, DiffJson = JsonSerializer.Serialize(new { created = new { enabled = false, value = JsonElementFrom(valueJson!) } }) });
        }
        db.FeatureFlags.Add(flag);
        AddAudit(db, scope.OrganizationId, scope.UserId, "flag.created", "feature_flag", flag.Id, null, new { after = new { flag.Key, flag.Name, type = flag.Type.ToString().ToLower(), defaultValue = JsonElementFrom(valueJson!) } }, request.Reason);
        AddOutbox(db, "flag.created", new { flag.Id, flag.ProjectId });
        foreach (var environment in environments) AddOutbox(db, "flag.configuration.updated", new { flagId = flag.Id, environmentId = environment.Id, version = 1 });
        await db.SaveChangesAsync(); Invalidate(context, environments.Select(x => x.Id)); return Results.Created($"/api/flags/{flag.Id}", FlagResponse(flag));
    }

    private static async Task<IResult> GetFlag(Guid flagId, HttpContext context, AppDbContext db)
    {
        var scope = await FlagScope(context, db, flagId); if (scope is null) return Program.NotFound();
        var flag = await db.FeatureFlags.AsNoTracking().Include(x => x.OwnerUser).Include(x => x.EnvironmentStates).ThenInclude(x => x.Environment)
            .SingleAsync(x => x.Id == flagId && x.Project.OrganizationId == scope.OrganizationId);
        return Results.Ok(FlagResponse(flag));
    }

    private static async Task<IResult> UpdateFlag(Guid flagId, UpdateFlagRequest request, HttpContext context, AppDbContext db)
    {
        var scope = await FlagScope(context, db, flagId); if (scope is null) return Program.NotFound();
        if (!CanWriteFlags(scope.Role)) return Program.Forbidden();
        var flag = await db.FeatureFlags.Include(x => x.OwnerUser).Include(x => x.EnvironmentStates).ThenInclude(x => x.Environment).SingleAsync(x => x.Id == flagId && x.Project.OrganizationId == scope.OrganizationId);
        var before = new { flag.Name, flag.Description, flag.TagsJson, flag.OwnerUserId, Status = flag.Status.ToString().ToLower(), flag.DefaultValueJson };
        if (request.Name is not null) { var name = request.Name.Trim(); if (name.Length is 0 or > 160) return Program.Validation("Flag name must contain 1–160 characters."); flag.Name = name; }
        if (request.Description is not null) { var description = request.Description.Trim(); if (description.Length > 1000) return Program.Validation("Description is too long."); flag.Description = description; }
        if (request.Tags is not null) { var tags = NormalizeTags(request.Tags); if (tags is null) return Program.Validation("Invalid tags."); flag.TagsJson = JsonSerializer.Serialize(tags); }
        if (request.OwnerUserId is not null) { if (!await db.Memberships.AnyAsync(x => x.OrganizationId == scope.OrganizationId && x.UserId == request.OwnerUserId)) return Program.Validation("Flag owner must belong to the organization."); flag.OwnerUserId = request.OwnerUserId; }
        if (request.Status is not null)
        {
            if (!Enum.TryParse<FlagStatus>(request.Status, true, out var status)) return Program.Validation("Unknown flag status.");
            flag.Status = status;
        }
        if (request.DefaultValue is not null) { if (!TryValue(flag.Type, request.DefaultValue.Value, out var json, out var error)) return Program.Validation(error!); flag.DefaultValueJson = json!; }
        flag.UpdatedAt = DateTimeOffset.UtcNow;
        AddAudit(db, scope.OrganizationId, scope.UserId, "flag.updated", "feature_flag", flag.Id, null, new { before, after = new { flag.Name, flag.Description, flag.TagsJson, flag.OwnerUserId, Status = flag.Status.ToString().ToLower(), flag.DefaultValueJson } }, request.Reason);
        AddOutbox(db, "flag.updated", new { flag.Id, flag.ProjectId });
        foreach (var environment in flag.EnvironmentStates) AddOutbox(db, "flag.configuration.updated", new { flagId = flag.Id, environmentId = environment.EnvironmentId, version = environment.CurrentVersion });
        await db.SaveChangesAsync(); Invalidate(context, flag.EnvironmentStates.Select(x => x.EnvironmentId)); return Results.Ok(FlagResponse(flag));
    }

    private static async Task<IResult> UpdateFlagEnvironment(Guid flagId, Guid environmentId, FlagEnvironmentRequest request, HttpContext context, AppDbContext db)
    {
        var scope = await FlagScope(context, db, flagId); if (scope is null) return Program.NotFound();
        if (!CanWriteFlags(scope.Role)) return Program.Forbidden();
        var flag = await db.FeatureFlags.SingleAsync(x => x.Id == flagId && x.Project.OrganizationId == scope.OrganizationId);
        var state = await db.FlagEnvironmentStates.Include(x => x.Environment).SingleOrDefaultAsync(x => x.FeatureFlagId == flagId && x.EnvironmentId == environmentId && x.Environment.ProjectId == flag.ProjectId);
        if (state is null) return Program.NotFound();
        if (request.ExpectedVersion is not null && request.ExpectedVersion != state.CurrentVersion) return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Concurrency conflict.", detail: "The flag changed after it was loaded. Refresh and retry.");
        if (!TryValue(flag.Type, request.Value, out var valueJson, out var error)) return Program.Validation(error!);
        var rulesJson = state.RulesJson;
        if (request.Rules is not null)
        {
            if (!EvaluationRules.TryNormalize(flag.Type, request.Rules, out var rules, out var rulesError)) return Program.Validation(rulesError!);
            rulesJson = JsonSerializer.Serialize(rules, EvaluationRules.JsonOptions);
        }
        var before = new { state.Enabled, value = JsonElementFrom(state.ValueJson), rules = JsonElementFrom(state.RulesJson), version = state.CurrentVersion };
        var now = DateTimeOffset.UtcNow;
        await db.Rollouts.Where(x => x.FeatureFlagId == flagId && x.EnvironmentId == environmentId && (x.Status == RolloutStatus.Scheduled || x.Status == RolloutStatus.Running))
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, RolloutStatus.Cancelled).SetProperty(x => x.CancelledAt, now).SetProperty(x => x.NextStepAtUtc, (DateTimeOffset?)null).SetProperty(x => x.UpdatedAt, now).SetProperty(x => x.Revision, x => x.Revision + 1));
        state.Enabled = request.Enabled; state.ValueJson = valueJson!; state.RulesJson = rulesJson; state.CurrentVersion++; state.UpdatedAt = DateTimeOffset.UtcNow; flag.UpdatedAt = state.UpdatedAt;
        var diff = new { before, after = new { state.Enabled, value = JsonElementFrom(valueJson!), rules = JsonElementFrom(rulesJson), version = state.CurrentVersion } };
        db.FlagVersions.Add(new FlagVersion { FeatureFlagId = flagId, EnvironmentId = environmentId, Version = state.CurrentVersion, Enabled = state.Enabled, ValueJson = valueJson!, RulesJson = rulesJson, ActorUserId = scope.UserId, Reason = request.Reason, DiffJson = JsonSerializer.Serialize(diff) });
        AddAudit(db, scope.OrganizationId, scope.UserId, "flag.environment.updated", "feature_flag", flag.Id, environmentId, diff, request.Reason);
        AddOutbox(db, "flag.configuration.updated", new { flag.Id, environmentId, version = state.CurrentVersion });
        await db.SaveChangesAsync(); Invalidate(context, [environmentId]); return Results.Ok(new { state.EnvironmentId, state.Enabled, value = JsonElementFrom(state.ValueJson), rules = JsonElementFrom(state.RulesJson), version = state.CurrentVersion, state.UpdatedAt });
    }

    private static async Task<IResult> ListVersions(Guid flagId, Guid? environmentId, HttpContext context, AppDbContext db)
    {
        var scope = await FlagScope(context, db, flagId); if (scope is null) return Program.NotFound();
        var query = db.FlagVersions.AsNoTracking().Where(x => x.FeatureFlagId == flagId && x.FeatureFlag.Project.OrganizationId == scope.OrganizationId);
        if (environmentId is not null) query = query.Where(x => x.EnvironmentId == environmentId);
        var versions = await query.OrderByDescending(x => x.CreatedAt).Select(x => new { x.Id, x.EnvironmentId, environment = x.Environment.Key, x.Version, x.Enabled, x.ValueJson, x.RulesJson, x.ActorUserId, actor = x.ActorUser.DisplayName, x.Reason, x.DiffJson, x.CreatedAt }).ToListAsync();
        return Results.Ok(versions.Select(x => new { x.Id, x.EnvironmentId, x.environment, x.Version, x.Enabled, value = JsonElementFrom(x.ValueJson), rules = JsonElementFrom(x.RulesJson), x.ActorUserId, x.actor, x.Reason, diff = JsonElementFrom(x.DiffJson), x.CreatedAt }));
    }

    private static async Task<IResult> CompareVersions(Guid flagId, Guid environmentId, int from, int to, HttpContext context, AppDbContext db)
    {
        var scope = await FlagScope(context, db, flagId); if (scope is null) return Program.NotFound();
        var versions = await db.FlagVersions.AsNoTracking().Where(x => x.FeatureFlagId == flagId && x.EnvironmentId == environmentId && (x.Version == from || x.Version == to) && x.FeatureFlag.Project.OrganizationId == scope.OrganizationId).ToListAsync();
        var left = versions.SingleOrDefault(x => x.Version == from); var right = versions.SingleOrDefault(x => x.Version == to); if (left is null || right is null) return Program.NotFound();
        return Results.Ok(new { from = new { left.Version, left.Enabled, value = JsonElementFrom(left.ValueJson), rules = JsonElementFrom(left.RulesJson) }, to = new { right.Version, right.Enabled, value = JsonElementFrom(right.ValueJson), rules = JsonElementFrom(right.RulesJson) }, changes = new { enabled = new { from = left.Enabled, to = right.Enabled }, value = new { from = JsonElementFrom(left.ValueJson), to = JsonElementFrom(right.ValueJson) }, rules = new { from = JsonElementFrom(left.RulesJson), to = JsonElementFrom(right.RulesJson) } } });
    }

    private static async Task<IResult> RestoreVersion(Guid flagId, Guid versionId, RestoreRequest request, HttpContext context, AppDbContext db)
    {
        var scope = await FlagScope(context, db, flagId); if (scope is null) return Program.NotFound();
        if (!CanWriteFlags(scope.Role)) return Program.Forbidden();
        var source = await db.FlagVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == versionId && x.FeatureFlagId == flagId && x.FeatureFlag.Project.OrganizationId == scope.OrganizationId); if (source is null) return Program.NotFound();
        var state = await db.FlagEnvironmentStates.SingleAsync(x => x.FeatureFlagId == flagId && x.EnvironmentId == source.EnvironmentId);
        var now = DateTimeOffset.UtcNow;
        await db.Rollouts.Where(x => x.FeatureFlagId == flagId && x.EnvironmentId == source.EnvironmentId && (x.Status == RolloutStatus.Scheduled || x.Status == RolloutStatus.Running))
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, RolloutStatus.Cancelled).SetProperty(x => x.CancelledAt, now).SetProperty(x => x.NextStepAtUtc, (DateTimeOffset?)null).SetProperty(x => x.UpdatedAt, now).SetProperty(x => x.Revision, x => x.Revision + 1));
        var before = new { state.Enabled, value = JsonElementFrom(state.ValueJson), version = state.CurrentVersion };
        state.Enabled = source.Enabled; state.ValueJson = source.ValueJson; state.RulesJson = source.RulesJson; state.CurrentVersion++; state.UpdatedAt = DateTimeOffset.UtcNow;
        var diff = new { restoredFrom = source.Version, before, after = new { state.Enabled, value = JsonElementFrom(state.ValueJson), rules = JsonElementFrom(state.RulesJson), version = state.CurrentVersion } };
        var restored = new FlagVersion { FeatureFlagId = flagId, EnvironmentId = source.EnvironmentId, Version = state.CurrentVersion, Enabled = source.Enabled, ValueJson = source.ValueJson, RulesJson = source.RulesJson, ActorUserId = scope.UserId, Reason = request.Reason, DiffJson = JsonSerializer.Serialize(diff) };
        db.FlagVersions.Add(restored); AddAudit(db, scope.OrganizationId, scope.UserId, "flag.version.restored", "feature_flag", flagId, source.EnvironmentId, diff, request.Reason); AddOutbox(db, "flag.configuration.updated", new { flagId, source.EnvironmentId, version = state.CurrentVersion });
        await db.SaveChangesAsync(); Invalidate(context, [source.EnvironmentId]); return Results.Ok(new { restored.Id, restored.EnvironmentId, restored.Version, restored.Enabled, value = JsonElementFrom(restored.ValueJson), rules = JsonElementFrom(restored.RulesJson), restored.Reason, restored.CreatedAt });
    }

    private static async Task<IResult> ListAudit(Guid organizationId, int limit, HttpContext context, AppDbContext db)
    {
        if (await Program.MembershipFor(context, db, organizationId) is null) return Program.NotFound();
        limit = Math.Clamp(limit == 0 ? 50 : limit, 1, 200);
        var events = await db.AuditEvents.AsNoTracking().Where(x => x.OrganizationId == organizationId).OrderByDescending(x => x.OccurredAt).Take(limit)
            .Select(x => new { x.Id, x.Action, x.ResourceType, x.ResourceId, x.EnvironmentId, x.ActorUserId, actor = x.ActorUser.DisplayName, x.DiffJson, x.Reason, x.OccurredAt }).ToListAsync();
        return Results.Ok(events.Select(x => new { x.Id, x.Action, x.ResourceType, x.ResourceId, x.EnvironmentId, x.ActorUserId, x.actor, diff = JsonElementFrom(x.DiffJson), x.Reason, x.OccurredAt }));
    }

    private static object ProjectResponse(Project project, MembershipRole role) => new { project.Id, project.OrganizationId, project.Name, project.Key, project.Description, status = project.Status.ToString().ToLower(), role = role.ToString().ToLower(), environments = project.Environments.OrderBy(x => x.SortOrder).Select(x => new { x.Id, x.Name, x.Key, status = x.Status.ToString().ToLower(), x.SortOrder }), project.CreatedAt };
    private static object FlagResponse(FeatureFlag flag) => new { flag.Id, flag.ProjectId, flag.Key, flag.Name, flag.Description, type = flag.Type.ToString().ToLower(), defaultValue = JsonElementFrom(flag.DefaultValueJson), tags = Deserialize<string[]>(flag.TagsJson), flag.OwnerUserId, owner = flag.OwnerUser?.DisplayName, status = flag.Status.ToString().ToLower(), environments = flag.EnvironmentStates.OrderBy(x => x.Environment.SortOrder).Select(x => new { x.EnvironmentId, environment = x.Environment.Key, name = x.Environment.Name, x.Enabled, value = JsonElementFrom(x.ValueJson), rules = JsonElementFrom(x.RulesJson), version = x.CurrentVersion, x.UpdatedAt }), flag.CreatedAt, flag.UpdatedAt };
    private static bool CanManageProject(MembershipRole role) => role is MembershipRole.Owner or MembershipRole.Admin;
    private static bool CanWriteFlags(MembershipRole role) => role is MembershipRole.Owner or MembershipRole.Admin or MembershipRole.Developer;

    private static async Task<AccessScope?> ProjectScope(HttpContext context, AppDbContext db, Guid projectId)
    {
        var user = await Program.CurrentUser(context, db); if (user is null) return null;
        return await (from project in db.Projects.AsNoTracking() join membership in db.Memberships.AsNoTracking() on project.OrganizationId equals membership.OrganizationId where project.Id == projectId && membership.UserId == user.Id select new AccessScope(project.OrganizationId, project.Id, membership.UserId, membership.Role)).SingleOrDefaultAsync();
    }
    private static async Task<AccessScope?> EnvironmentScope(HttpContext context, AppDbContext db, Guid environmentId)
    {
        var user = await Program.CurrentUser(context, db); if (user is null) return null;
        return await (from environment in db.ProjectEnvironments.AsNoTracking() join project in db.Projects.AsNoTracking() on environment.ProjectId equals project.Id join membership in db.Memberships.AsNoTracking() on project.OrganizationId equals membership.OrganizationId where environment.Id == environmentId && membership.UserId == user.Id select new AccessScope(project.OrganizationId, project.Id, membership.UserId, membership.Role)).SingleOrDefaultAsync();
    }
    private static async Task<AccessScope?> FlagScope(HttpContext context, AppDbContext db, Guid flagId)
    {
        var user = await Program.CurrentUser(context, db); if (user is null) return null;
        return await (from flag in db.FeatureFlags.AsNoTracking() join project in db.Projects.AsNoTracking() on flag.ProjectId equals project.Id join membership in db.Memberships.AsNoTracking() on project.OrganizationId equals membership.OrganizationId where flag.Id == flagId && membership.UserId == user.Id select new AccessScope(project.OrganizationId, project.Id, membership.UserId, membership.Role)).SingleOrDefaultAsync();
    }

    private static (EnvironmentApiKey Entity, string Secret) NewApiKey(Guid environmentId, string name, Guid actorId, IConfiguration configuration)
    {
        var prefix = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)); var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)); var secret = $"sy_sdk_{prefix}_{token}";
        var hash = ApiKeySecurity.Hash(secret, configuration);
        return (new EnvironmentApiKey { EnvironmentId = environmentId, Name = name, Prefix = prefix, SecretHash = hash, CreatedByUserId = actorId }, secret);
    }
    private static bool TryFlagType(string? value, out FlagType type) => Enum.TryParse(value, true, out type);
    private static bool TryValue(FlagType type, JsonElement value, out string? json, out string? error)
    {
        json = null; error = null;
        var valid = type switch { FlagType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False, FlagType.String => value.ValueKind == JsonValueKind.String, FlagType.Number => value.ValueKind == JsonValueKind.Number, FlagType.Json => value.ValueKind is JsonValueKind.Object or JsonValueKind.Array, _ => false };
        if (!valid) { error = $"Value does not match flag type {type.ToString().ToLower()}."; return false; }
        json = value.GetRawText(); if (json.Length > 64_000) { error = "Flag value exceeds 64 KB."; json = null; return false; }
        return true;
    }
    private static string[]? NormalizeTags(string[]? tags)
    {
        if (tags is null) return []; var normalized = tags.Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToArray(); return normalized.Length > 20 || normalized.Any(x => x.Length > 40) ? null : normalized;
    }
    private static JsonElement JsonElementFrom(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json)!;
    private static void AddAudit(AppDbContext db, Guid organizationId, Guid actorId, string action, string resourceType, Guid resourceId, Guid? environmentId, object diff, string? reason = null) => db.AuditEvents.Add(new AuditEvent { OrganizationId = organizationId, ActorUserId = actorId, Action = action, ResourceType = resourceType, ResourceId = resourceId, EnvironmentId = environmentId, DiffJson = JsonSerializer.Serialize(diff), Reason = reason });
    private static void AddOutbox(AppDbContext db, string type, object payload)
    {
        var document = JsonSerializer.SerializeToNode(payload)!.AsObject();
        if (System.Diagnostics.Activity.Current?.Id is { } traceParent) document["traceparent"] = traceParent;
        db.OutboxMessages.Add(new OutboxMessage { Type = type, PayloadJson = document.ToJsonString() });
    }
    private static void Invalidate(HttpContext context, IEnumerable<Guid> environmentIds)
    {
        var cache = context.RequestServices.GetRequiredService<IFlagConfigurationCache>();
        var keyCache = context.RequestServices.GetRequiredService<ISdkKeyAuthenticationCache>();
        var changes = context.RequestServices.GetRequiredService<IConfigurationChangeHub>();
        foreach (var environmentId in environmentIds) { cache.Invalidate(environmentId); keyCache.InvalidateEnvironment(environmentId); changes.Publish(environmentId); }
    }
    private static void InvalidateKey(HttpContext context, string secretHash) => context.RequestServices.GetRequiredService<ISdkKeyAuthenticationCache>().Invalidate(secretHash);

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)] private static partial Regex KeyRegex();
    [GeneratedRegex("^[a-z][a-z0-9._-]{1,119}$", RegexOptions.CultureInvariant)] private static partial Regex FlagKeyRegex();
    private sealed record AccessScope(Guid OrganizationId, Guid ProjectId, Guid UserId, MembershipRole Role);
}

public sealed record ProjectRequest(string? Name, string? Key, string? Description);
public sealed record ProjectUpdateRequest(string? Name, string? Description, string? Status);
public sealed record EnvironmentUpdateRequest(string? Name, string? Status);
public sealed record ApiKeyRequest(string? Name);
public sealed record CreateFlagRequest(string? Key, string? Name, string? Description, string? Type, JsonElement DefaultValue, string[]? Tags, Guid? OwnerUserId, string? Reason);
public sealed record UpdateFlagRequest(string? Name, string? Description, string? Status, JsonElement? DefaultValue, string[]? Tags, Guid? OwnerUserId, string? Reason);
public sealed record FlagEnvironmentRequest(bool Enabled, JsonElement Value, string? Reason, TargetingRuleRequest[]? Rules = null, int? ExpectedVersion = null);
public sealed record RestoreRequest(string? Reason);

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Switchyard.Api;

public sealed record EvaluationRequest(string? FlagKey, JsonElement? Context);
public sealed record EvaluationResponse(string FlagKey, JsonElement Value, string Variant, string Reason, int Version);
public sealed record TargetingRuleRequest(int Priority, string? Name, string? Match, RuleConditionRequest[]? Conditions, JsonElement Value, string? Variant, decimal? Percentage);
public sealed record RuleConditionRequest(string? Attribute, string? Operator, JsonElement Value);
public sealed record NormalizedRule(int Priority, string Name, string Match, RuleConditionRequest[] Conditions, JsonElement Value, string Variant, decimal? Percentage);

public static class EvaluationRules
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> Operators = new(StringComparer.OrdinalIgnoreCase)
    {
        "equals", "notEquals", "in", "contains", "startsWith", "endsWith", "exists", "semverGte", "before", "after"
    };

    public static bool TryNormalize(FlagType type, TargetingRuleRequest[]? requests, out NormalizedRule[] rules, out string? error)
    {
        rules = []; error = null;
        if (requests is null) return true;
        if (requests.Length > 100) { error = "Use at most 100 targeting rules."; return false; }
        var normalized = new List<NormalizedRule>(requests.Length);
        foreach (var request in requests)
        {
            var match = request.Match?.Trim().ToLowerInvariant() ?? "all";
            if (match is not ("all" or "any")) { error = "Rule match must be 'all' or 'any'."; return false; }
            if (request.Priority is < 0 or > 10_000) { error = "Rule priority must be between 0 and 10,000."; return false; }
            var conditions = request.Conditions ?? [];
            if (conditions.Length is 0 or > 20) { error = "Each rule needs 1–20 conditions."; return false; }
            foreach (var condition in conditions)
            {
                if (string.IsNullOrWhiteSpace(condition.Attribute) || condition.Attribute.Length > 120 || string.IsNullOrWhiteSpace(condition.Operator) || !Operators.Contains(condition.Operator))
                { error = "A rule condition has an unsupported attribute or operator."; return false; }
            }
            if (!ValueMatches(type, request.Value)) { error = $"Rule value does not match flag type {type.ToString().ToLowerInvariant()}."; return false; }
            if (request.Percentage is < 0 or > 100) { error = "Percentage must be between 0 and 100."; return false; }
            var name = string.IsNullOrWhiteSpace(request.Name) ? $"Rule {request.Priority}" : request.Name.Trim();
            if (name.Length > 120) { error = "Rule name is too long."; return false; }
            var variant = string.IsNullOrWhiteSpace(request.Variant) ? "targeted" : request.Variant.Trim();
            if (variant.Length > 80) { error = "Variant is too long."; return false; }
            normalized.Add(new NormalizedRule(request.Priority, name, match, conditions, request.Value.Clone(), variant, request.Percentage));
        }
        rules = normalized.OrderBy(x => x.Priority).ToArray();
        return true;
    }

    public static EvaluationResult Evaluate(CachedFlag flag, IReadOnlyDictionary<string, JsonElement> context, Guid environmentId)
    {
        if (!flag.Enabled) return new(flag.Value, "disabled", "FLAG_DISABLED", flag.Version);
        foreach (var rule in flag.Rules)
        {
            var matches = rule.Match == "any"
                ? rule.Conditions.Any(condition => ConditionMatches(condition, context))
                : rule.Conditions.All(condition => ConditionMatches(condition, context));
            if (!matches) continue;
            if (rule.Percentage is not null)
            {
                if (!context.TryGetValue("targetingKey", out var targetingKey) || targetingKey.ValueKind != JsonValueKind.String) continue;
                if (PercentageBucket(environmentId, flag.Key, targetingKey.GetString()!) >= rule.Percentage.Value) continue;
                return new(rule.Value, rule.Variant, "PERCENTAGE_ROLLOUT", flag.Version);
            }
            return new(rule.Value, rule.Variant, "TARGETING_MATCH", flag.Version);
        }
        return new(flag.Value, "default", "DEFAULT", flag.Version);
    }

    public static decimal PercentageBucket(Guid environmentId, string flagKey, string targetingKey)
    {
        var canonical = $"switchyard-v1\n{environmentId:N}\n{flagKey}\n{targetingKey}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        var value = BinaryPrimitives.ReadUInt64BigEndian(hash);
        return (value % 100_000) / 1_000m;
    }

    public static IReadOnlyDictionary<string, JsonElement>? NormalizeContext(JsonElement? input, out string? error, TimeProvider? timeProvider = null)
    {
        error = null;
        if (input is null || input.Value.ValueKind != JsonValueKind.Object) { error = "Context must be a JSON object."; return null; }
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in input.Value.EnumerateObject())
        {
            if (result.Count >= 64 || property.Name.Length > 120) { error = "Context exceeds attribute limits."; return null; }
            var name = CanonicalAttribute(property.Name);
            var value = property.Value.Clone();
            if (value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString()!;
                if (text.Length > 2_000) { error = "A context value is too long."; return null; }
                if (name is "email" or "plan") value = JsonSerializer.SerializeToElement(text.Trim().ToLowerInvariant());
                else if (name == "country") value = JsonSerializer.SerializeToElement(text.Trim().ToUpperInvariant());
            }
            result[name] = value;
        }
        result["currentTime"] = JsonSerializer.SerializeToElement((timeProvider ?? TimeProvider.System).GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
        return result;
    }

    private static string CanonicalAttribute(string name) => name.Trim() switch
    {
        "userId" or "userID" or "id" => "targetingKey",
        "app_version" or "applicationVersion" => "appVersion",
        "now" => "currentTime",
        var other => other
    };

    private static bool ConditionMatches(RuleConditionRequest condition, IReadOnlyDictionary<string, JsonElement> context)
    {
        var attribute = CanonicalAttribute(condition.Attribute!.Trim());
        if (!TryResolveAttribute(context, attribute, out var actual)) return condition.Operator!.Equals("exists", StringComparison.OrdinalIgnoreCase) && condition.Value.ValueKind == JsonValueKind.False;
        var op = condition.Operator!;
        if (op.Equals("exists", StringComparison.OrdinalIgnoreCase)) return condition.Value.ValueKind != JsonValueKind.False;
        if (op.Equals("in", StringComparison.OrdinalIgnoreCase) && condition.Value.ValueKind == JsonValueKind.Array)
            return condition.Value.EnumerateArray().Any(expected => ScalarEquals(actual, expected));
        if (op.Equals("equals", StringComparison.OrdinalIgnoreCase)) return ScalarEquals(actual, condition.Value);
        if (op.Equals("notEquals", StringComparison.OrdinalIgnoreCase)) return !ScalarEquals(actual, condition.Value);
        var actualText = ScalarText(actual); var expectedText = ScalarText(condition.Value);
        if (actualText is null || expectedText is null) return false;
        return op.ToLowerInvariant() switch
        {
            "contains" => actualText.Contains(expectedText, StringComparison.OrdinalIgnoreCase),
            "startswith" => actualText.StartsWith(expectedText, StringComparison.OrdinalIgnoreCase),
            "endswith" => actualText.EndsWith(expectedText, StringComparison.OrdinalIgnoreCase),
            "semvergte" => TryCompareSemVer(actualText, expectedText, out var comparison) && comparison >= 0,
            "before" => DateTimeOffset.TryParse(actualText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var actualDate) && DateTimeOffset.TryParse(expectedText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expectedDate) && actualDate < expectedDate,
            "after" => DateTimeOffset.TryParse(actualText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var actualDate) && DateTimeOffset.TryParse(expectedText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expectedDate) && actualDate > expectedDate,
            _ => false
        };
    }

    private static bool TryResolveAttribute(IReadOnlyDictionary<string, JsonElement> context, string attribute, out JsonElement value)
    {
        if (context.TryGetValue(attribute, out value)) return true;
        if (attribute.StartsWith("custom.", StringComparison.OrdinalIgnoreCase) && context.TryGetValue("custom", out var custom) && custom.ValueKind == JsonValueKind.Object)
        {
            var key = attribute[7..];
            foreach (var property in custom.EnumerateObject()) if (property.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) { value = property.Value; return true; }
        }
        value = default; return false;
    }

    private static bool ScalarEquals(JsonElement left, JsonElement right)
    {
        if (left.ValueKind == JsonValueKind.Number && right.ValueKind == JsonValueKind.Number) return left.GetDecimal() == right.GetDecimal();
        var leftText = ScalarText(left); var rightText = ScalarText(right);
        return leftText is not null && rightText is not null && leftText.Equals(rightText, StringComparison.OrdinalIgnoreCase);
    }
    private static string? ScalarText(JsonElement value) => value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), JsonValueKind.True => "true", JsonValueKind.False => "false", _ => null };
    private static bool ValueMatches(FlagType type, JsonElement value) => type switch { FlagType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False, FlagType.String => value.ValueKind == JsonValueKind.String, FlagType.Number => value.ValueKind == JsonValueKind.Number, FlagType.Json => value.ValueKind is JsonValueKind.Object or JsonValueKind.Array, _ => false };
    private static bool TryCompareSemVer(string left, string right, out int comparison)
    {
        comparison = 0; var a = left.Split('-', 2)[0].Split('.'); var b = right.Split('-', 2)[0].Split('.');
        if (a.Length is < 1 or > 4 || b.Length is < 1 or > 4) return false;
        for (var index = 0; index < Math.Max(a.Length, b.Length); index++)
        {
            if (!int.TryParse(index < a.Length ? a[index] : "0", out var av) || !int.TryParse(index < b.Length ? b[index] : "0", out var bv)) return false;
            if (av == bv) continue; comparison = av.CompareTo(bv); return true;
        }
        return true;
    }
}

public sealed record EvaluationResult(JsonElement Value, string Variant, string Reason, int Version);
public sealed record SdkKeyScope(Guid EnvironmentId);

public interface ISdkKeyAuthenticationCache
{
    Task<SdkKeyScope?> Authenticate(string prefix, string secretHash, CancellationToken cancellationToken);
    void Invalidate(string secretHash);
    void InvalidateEnvironment(Guid environmentId);
}

public sealed class SdkKeyAuthenticationCache(IServiceScopeFactory scopeFactory, TimeProvider timeProvider) : ISdkKeyAuthenticationCache
{
    private readonly ConcurrentDictionary<string, KeyEntry> _entries = new(StringComparer.Ordinal);
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(30);

    public async Task<SdkKeyScope?> Authenticate(string prefix, string secretHash, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (_entries.TryGetValue(secretHash, out var cached) && cached.ExpiresAt > now) return cached.Scope;
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var candidates = await db.ApiKeys.AsNoTracking().Where(x => x.Prefix == prefix && x.RevokedAt == null && x.Environment.Status == RecordStatus.Active && x.Environment.Project.Status == RecordStatus.Active && x.Environment.Project.Organization.Status == RecordStatus.Active)
            .Select(x => new { x.EnvironmentId, x.SecretHash }).ToListAsync(cancellationToken);
        var key = candidates.SingleOrDefault(x => FixedEquals(x.SecretHash, secretHash));
        if (key is null) return null;
        var result = new SdkKeyScope(key.EnvironmentId);
        _entries[secretHash] = new KeyEntry(result, now + FreshFor);
        return result;
    }

    public void Invalidate(string secretHash) => _entries.TryRemove(secretHash, out _);
    public void InvalidateEnvironment(Guid environmentId)
    {
        foreach (var entry in _entries.Where(x => x.Value.Scope.EnvironmentId == environmentId)) _entries.TryRemove(entry.Key, out _);
    }
    private static bool FixedEquals(string left, string right) => left.Length == right.Length && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(left), Encoding.ASCII.GetBytes(right));
    private sealed record KeyEntry(SdkKeyScope Scope, DateTimeOffset ExpiresAt);
}

public sealed record CachedFlag(Guid Id, string Key, FlagType Type, bool Enabled, JsonElement Value, int Version, NormalizedRule[] Rules);
public sealed record EnvironmentConfiguration(Guid OrganizationId, Guid ProjectId, Guid EnvironmentId, IReadOnlyDictionary<string, CachedFlag> Flags);
public enum CacheDisposition { Hit, Miss, StaleFallback }
public sealed record ConfigurationLookup(EnvironmentConfiguration Configuration, CacheDisposition Disposition);

public interface IFlagConfigurationCache
{
    Task<ConfigurationLookup?> Get(Guid environmentId, CancellationToken cancellationToken);
    void Invalidate(Guid environmentId);
}

public interface IFlagConfigurationSource { Task<EnvironmentConfiguration?> Load(Guid environmentId, CancellationToken cancellationToken); }

public sealed class EfFlagConfigurationSource(IServiceScopeFactory scopeFactory) : IFlagConfigurationSource
{
    public async Task<EnvironmentConfiguration?> Load(Guid environmentId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var environment = await db.ProjectEnvironments.AsNoTracking().Where(x => x.Id == environmentId && x.Status == RecordStatus.Active && x.Project.Status == RecordStatus.Active && x.Project.Organization.Status == RecordStatus.Active)
            .Select(x => new { x.Id, x.ProjectId, x.Project.OrganizationId }).SingleOrDefaultAsync(cancellationToken);
        if (environment is null) return null;
        var rows = await db.FlagEnvironmentStates.AsNoTracking().Where(x => x.EnvironmentId == environmentId && x.FeatureFlag.Status == FlagStatus.Active)
            .Select(x => new { x.FeatureFlagId, x.FeatureFlag.Key, x.FeatureFlag.Type, x.Enabled, x.ValueJson, x.RulesJson, x.CurrentVersion }).ToListAsync(cancellationToken);
        var flags = rows.ToDictionary(x => x.Key, x => new CachedFlag(x.FeatureFlagId, x.Key, x.Type, x.Enabled, JsonDocument.Parse(x.ValueJson).RootElement.Clone(), x.CurrentVersion, JsonSerializer.Deserialize<NormalizedRule[]>(x.RulesJson, EvaluationRules.JsonOptions) ?? []), StringComparer.OrdinalIgnoreCase);
        return new EnvironmentConfiguration(environment.OrganizationId, environment.ProjectId, environment.Id, flags);
    }
}

public sealed class FlagConfigurationCache(IFlagConfigurationSource source, TimeProvider timeProvider, ILogger<FlagConfigurationCache> logger) : IFlagConfigurationCache
{
    private readonly ConcurrentDictionary<Guid, CacheEntry> _entries = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StaleFor = TimeSpan.FromMinutes(5);

    public async Task<ConfigurationLookup?> Get(Guid environmentId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (_entries.TryGetValue(environmentId, out var cached) && cached.FreshUntil > now) return new(cached.Configuration, CacheDisposition.Hit);
        var gate = _locks.GetOrAdd(environmentId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (_entries.TryGetValue(environmentId, out cached) && cached.FreshUntil > now) return new(cached.Configuration, CacheDisposition.Hit);
            try
            {
                var configuration = await source.Load(environmentId, cancellationToken);
                if (configuration is null) return null;
                _entries[environmentId] = new CacheEntry(configuration, now + FreshFor, now + StaleFor);
                return new(configuration, CacheDisposition.Miss);
            }
            catch (Exception exception) when (_entries.TryGetValue(environmentId, out cached) && cached.StaleUntil > now)
            {
                logger.LogWarning(exception, "Configuration reload failed; serving bounded stale configuration for {EnvironmentId}", environmentId);
                return new(cached.Configuration, CacheDisposition.StaleFallback);
            }
        }
        finally { gate.Release(); }
    }

    public void Invalidate(Guid environmentId) => _entries.TryRemove(environmentId, out _);
    private sealed record CacheEntry(EnvironmentConfiguration Configuration, DateTimeOffset FreshUntil, DateTimeOffset StaleUntil);
}

public interface IEvaluationTelemetry { bool TryEnqueue(EvaluationEvent evaluation); }

public sealed class EvaluationTelemetry(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<EvaluationTelemetry> logger) : BackgroundService, IEvaluationTelemetry
{
    private readonly Channel<EvaluationEvent> _channel = Channel.CreateBounded<EvaluationEvent>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true, SingleWriter = false });
    public bool TryEnqueue(EvaluationEvent evaluation)
    {
        var accepted = _channel.Writer.TryWrite(evaluation);
        if (!accepted) SwitchyardTelemetry.Dropped();
        return accepted;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var evaluation in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            if (configuration.GetValue<bool>("EvaluationTelemetry:DisablePersistence")) continue;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                db.EvaluationEvents.Add(evaluation); await db.SaveChangesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Evaluation telemetry persistence failed; the evaluation response was not affected."); }
        }
    }
}

public static class ApiKeySecurity
{
    public static string Hash(string secret, IConfiguration configuration)
    {
        var pepper = configuration["API_KEY_HASH_KEY"] ?? "local-development-api-key-pepper-change-me";
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(pepper), Encoding.UTF8.GetBytes(secret)));
    }
    public static string? Prefix(string secret)
    {
        var parts = secret.Split('_', 4, StringSplitOptions.None);
        return parts.Length == 4 && parts[0] == "sy" && parts[1] == "sdk" && parts[2].Length == 12 && parts[3].Length > 20 ? parts[2] : null;
    }
}

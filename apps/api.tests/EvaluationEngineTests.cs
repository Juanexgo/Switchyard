using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace Switchyard.Api.Tests;

public sealed class EvaluationEngineUnitTests
{
    private static readonly Guid EnvironmentId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Theory]
    [InlineData("user-123", "58.124")]
    [InlineData("alice", "80.675")]
    [InlineData("bob", "85.211")]
    [InlineData("稳定-user", "11.509")]
    public void Percentage_hash_has_stable_golden_vectors(string targetingKey, string expected)
        => Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), EvaluationRules.PercentageBucket(EnvironmentId, "new-checkout", targetingKey));

    [Fact]
    public void Percentage_assignment_is_stable_and_well_distributed()
    {
        var first = Enumerable.Range(0, 10_000).Select(index => EvaluationRules.PercentageBucket(EnvironmentId, "new-checkout", $"user-{index}")).ToArray();
        var second = Enumerable.Range(0, 10_000).Select(index => EvaluationRules.PercentageBucket(EnvironmentId, "new-checkout", $"user-{index}")).ToArray();
        Assert.Equal(first, second);
        Assert.InRange(first.Count(bucket => bucket < 25m), 2_300, 2_700);
    }

    [Fact]
    public void Rules_support_and_or_custom_semver_domain_and_date_conditions()
    {
        using var contextDocument = JsonDocument.Parse("""{"targetingKey":"user-1","email":"JUAN@EXAMPLE.COM","country":"mx","plan":"PRO","appVersion":"2.4.1","custom":{"cohort":"beta"},"now":"2026-07-20T12:00:00Z"}""");
        var context = EvaluationRules.NormalizeContext(contextDocument.RootElement, out var error, new ControlledTimeProvider());
        Assert.Null(error); Assert.NotNull(context);
        using var valueDocument = JsonDocument.Parse("true");
        var rules = new[]
        {
            new NormalizedRule(10, "Eligible", "all",
            [
                Condition("email", "endsWith", "\"@example.com\""),
                Condition("country", "equals", "\"MX\""),
                Condition("plan", "in", "[\"pro\",\"enterprise\"]"),
                Condition("appVersion", "semverGte", "\"2.3.0\""),
                Condition("custom.cohort", "equals", "\"beta\""),
                Condition("now", "before", "\"2026-08-01T00:00:00Z\"")
            ], valueDocument.RootElement.Clone(), "eligible", null)
        };
        var flag = new CachedFlag(Guid.NewGuid(), "new-checkout", FlagType.Boolean, true, JsonSerializer.SerializeToElement(false), 7, rules);
        var result = EvaluationRules.Evaluate(flag, context!, EnvironmentId);
        Assert.Equal("TARGETING_MATCH", result.Reason); Assert.Equal("eligible", result.Variant); Assert.True(result.Value.GetBoolean());

        var anyRule = rules[0] with { Match = "any", Conditions = [Condition("country", "equals", "\"US\""), Condition("plan", "equals", "\"pro\"")] };
        Assert.Equal("TARGETING_MATCH", EvaluationRules.Evaluate(flag with { Rules = [anyRule] }, context!, EnvironmentId).Reason);
    }

    [Fact]
    public async Task Cache_serves_bounded_stale_configuration_when_reload_fails()
    {
        var configuration = new EnvironmentConfiguration(Guid.NewGuid(), Guid.NewGuid(), EnvironmentId, new Dictionary<string, CachedFlag>());
        var source = new ControlledSource(configuration); var clock = new ControlledTimeProvider();
        var cache = new FlagConfigurationCache(source, clock, NullLogger<FlagConfigurationCache>.Instance);
        Assert.Equal(CacheDisposition.Miss, (await cache.Get(EnvironmentId, default))!.Disposition);
        Assert.Equal(CacheDisposition.Hit, (await cache.Get(EnvironmentId, default))!.Disposition);
        clock.Advance(TimeSpan.FromSeconds(31)); source.Fail = true;
        Assert.Equal(CacheDisposition.StaleFallback, (await cache.Get(EnvironmentId, default))!.Disposition);
    }

    private static RuleConditionRequest Condition(string attribute, string op, string json)
    {
        using var document = JsonDocument.Parse(json); return new(attribute, op, document.RootElement.Clone());
    }
    private sealed class ControlledSource(EnvironmentConfiguration configuration) : IFlagConfigurationSource
    {
        public bool Fail { get; set; }
        public Task<EnvironmentConfiguration?> Load(Guid environmentId, CancellationToken cancellationToken)
            => Fail ? throw new InvalidOperationException("Database unavailable") : Task.FromResult<EnvironmentConfiguration?>(configuration);
    }
    private sealed class ControlledTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 7, 20, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now += duration;
    }
}

public sealed class EvaluationApiTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly ITestOutputHelper _output;

    public EvaluationApiTests(ITestOutputHelper output)
    {
        _output = output;
        var connection = Environment.GetEnvironmentVariable("SWITCHYARD_TEST_DATABASE")
            ?? "Host=localhost;Port=54320;Database=switchyard_test;Username=switchyard;Password=local-development-only";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("DATABASE_URL", connection)
            .UseSetting("MigrateOnStart", "true")
            .UseSetting("API_KEY_HASH_KEY", "evaluation-integration-test-pepper")
            .UseSetting("EMAIL_VERIFICATION_FIXED_CODE", "123456")
            .UseSetting("EvaluationTelemetry:DisablePersistence", "true")
            .UseSetting("MailOutboxPath", Path.Combine(Path.GetTempPath(), "switchyard-test-mail"))
            .ConfigureServices(services =>
            {
                services.RemoveAll<IEvaluationTelemetry>();
                services.AddSingleton<IEvaluationTelemetry, ThrowingTelemetry>();
            }));
    }

    public async Task InitializeAsync()
    {
        _ = _factory.Server;
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync(); await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Evaluation_authenticates_environment_applies_rules_and_invalidates_cache()
    {
        var setup = await CreateScenario();
        var rules = new[] { new { priority = 10, name = "Pro customers", match = "all", conditions = new[] { new { attribute = "email", @operator = "endsWith", value = "@example.com" }, new { attribute = "plan", @operator = "equals", value = "pro" } }, value = true, variant = "pro-enabled", percentage = (decimal?)null } };
        var update = await setup.Owner.Patch($"/api/flags/{setup.FlagId}/environments/{setup.DevelopmentId}", new { enabled = true, value = false, reason = "Target pro users", rules });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var first = await Evaluate(setup.DevelopmentSecret, new { flagKey = "new-checkout", context = new { targetingKey = "user-123", email = "JUAN@EXAMPLE.COM", plan = "PRO" } });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode); Assert.Equal("miss", first.Headers.GetValues("X-Switchyard-Cache").Single());
        var result = await first.Content.ReadFromJsonAsync<EvaluationResultResponse>();
        Assert.NotNull(result); Assert.True(result.Value.GetBoolean()); Assert.Equal("pro-enabled", result.Variant); Assert.Equal("TARGETING_MATCH", result.Reason); Assert.Equal(2, result.Version);
        var second = await Evaluate(setup.DevelopmentSecret, new { flagKey = "new-checkout", context = new { targetingKey = "user-123", email = "juan@example.com", plan = "pro" } });
        Assert.Equal("hit", second.Headers.GetValues("X-Switchyard-Cache").Single());

        await setup.Owner.Patch($"/api/flags/{setup.FlagId}/environments/{setup.DevelopmentId}", new { enabled = true, value = true, reason = "Change default", rules = Array.Empty<object>() });
        var afterInvalidation = await Evaluate(setup.DevelopmentSecret, new { flagKey = "new-checkout", context = new { targetingKey = "other", plan = "free" } });
        Assert.Equal("miss", afterInvalidation.Headers.GetValues("X-Switchyard-Cache").Single());
        Assert.Equal("DEFAULT", (await afterInvalidation.Content.ReadFromJsonAsync<EvaluationResultResponse>())!.Reason);

        var staging = await Evaluate(setup.StagingSecret, new { flagKey = "new-checkout", context = new { targetingKey = "user-123", email = "juan@example.com", plan = "pro" } });
        var stagingResult = await staging.Content.ReadFromJsonAsync<EvaluationResultResponse>();
        Assert.Equal("FLAG_DISABLED", stagingResult!.Reason); Assert.False(stagingResult.Value.GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Evaluate("sy_sdk_000000000000_invalid-secret-material-123456", new { flagKey = "new-checkout", context = new { targetingKey = "user-123" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await setup.Owner.Delete($"/api/environments/{setup.DevelopmentId}/api-keys/{setup.DevelopmentKeyId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Evaluate(setup.DevelopmentSecret, new { flagKey = "new-checkout", context = new { targetingKey = "user-123" } })).StatusCode);
    }

    [Fact]
    public async Task Disabled_analytics_does_not_block_a_basic_parallel_load()
    {
        var setup = await CreateScenario();
        await setup.Owner.Patch($"/api/flags/{setup.FlagId}/environments/{setup.DevelopmentId}", new { enabled = true, value = true, reason = "Load baseline", rules = Array.Empty<object>() });
        _ = await Evaluate(setup.DevelopmentSecret, new { flagKey = "new-checkout", context = new { targetingKey = "warmup" } });
        var stopwatch = Stopwatch.StartNew();
        var requests = Enumerable.Range(0, 100).Select(index => TimedEvaluation(setup.DevelopmentSecret, index)).ToArray();
        var samples = await Task.WhenAll(requests); stopwatch.Stop();
        Assert.All(samples, sample => Assert.Equal(HttpStatusCode.OK, sample.Status));
        var ordered = samples.Select(x => x.Elapsed.TotalMilliseconds).Order().ToArray();
        var p95 = ordered[(int)Math.Ceiling(ordered.Length * .95) - 1];
        var rate = samples.Length / stopwatch.Elapsed.TotalSeconds;
        _output.WriteLine("Evaluation baseline: count={0}, errors=0, p95={1:F1}ms, throughput={2:F1} req/s", samples.Length, p95, rate);
        Assert.InRange(p95, 0, 2_000);
    }

    [Fact]
    public async Task Configuration_stream_authenticates_and_emits_committed_changes()
    {
        var setup = await CreateScenario();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/sdk/stream");
        request.Headers.Add("X-Switchyard-Key", setup.DevelopmentSecret);
        var response = await _factory.CreateClient().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellation.Token);
        using var reader = new StreamReader(stream);
        Assert.Equal("event: ready", await reader.ReadLineAsync(cancellation.Token));
        _ = await reader.ReadLineAsync(cancellation.Token); _ = await reader.ReadLineAsync(cancellation.Token);

        var update = await setup.Owner.Patch($"/api/flags/{setup.FlagId}/environments/{setup.DevelopmentId}", new { enabled = true, value = true, reason = "SSE contract", rules = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("event: configuration", await reader.ReadLineAsync(cancellation.Token));
        Assert.StartsWith("data: {", await reader.ReadLineAsync(cancellation.Token));
    }

    private async Task<(HttpStatusCode Status, TimeSpan Elapsed)> TimedEvaluation(string secret, int index)
    {
        var started = Stopwatch.GetTimestamp(); var response = await Evaluate(secret, new { flagKey = "new-checkout", context = new { targetingKey = $"load-{index}" } });
        return (response.StatusCode, Stopwatch.GetElapsedTime(started));
    }

    private async Task<HttpResponseMessage> Evaluate(string secret, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/sdk/evaluate") { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Switchyard-Key", secret); return await _factory.CreateClient().SendAsync(request);
    }

    private async Task<Scenario> CreateScenario()
    {
        var owner = await BrowserSession.Create(_factory.CreateClient());
        var email = $"eval-{Guid.NewGuid():N}@example.test";
        var registration = await owner.Post("/api/auth/register", new { email, password = "correct-horse-battery", displayName = "Evaluation Owner" });
        Assert.Equal(HttpStatusCode.Accepted, registration.StatusCode);
        var verification = await owner.Post("/api/auth/email/verify", new { email, code = "123456" });
        Assert.Equal(HttpStatusCode.OK, verification.StatusCode); owner.Capture(verification);
        var organization = await (await owner.Post("/api/organizations", new { name = "Evaluation Org", slug = $"eval-{Guid.NewGuid():N}" })).Content.ReadFromJsonAsync<OrganizationResponse>();
        var project = await (await owner.Post($"/api/organizations/{organization!.Id}/projects", new { name = "Evaluation Project", key = "evaluation", description = "Evaluation tests" })).Content.ReadFromJsonAsync<ProjectResponse>();
        var flag = await (await owner.Post($"/api/projects/{project!.Id}/flags", new { key = "new-checkout", name = "New checkout", description = "Evaluation flag", type = "boolean", defaultValue = false, tags = Array.Empty<string>(), reason = "Evaluation setup" })).Content.ReadFromJsonAsync<FlagResponse>();
        var developmentId = project.Environments.Single(x => x.Key == "development").Id; var stagingId = project.Environments.Single(x => x.Key == "staging").Id;
        var developmentKey = await (await owner.Post($"/api/environments/{developmentId}/api-keys", new { name = "Development" })).Content.ReadFromJsonAsync<ApiKeyResponse>();
        var stagingKey = await (await owner.Post($"/api/environments/{stagingId}/api-keys", new { name = "Staging" })).Content.ReadFromJsonAsync<ApiKeyResponse>();
        return new(owner, flag!.Id, developmentId, stagingId, developmentKey!.Id, developmentKey.Secret, stagingKey!.Secret);
    }

    private sealed record Scenario(BrowserSession Owner, Guid FlagId, Guid DevelopmentId, Guid StagingId, Guid DevelopmentKeyId, string DevelopmentSecret, string StagingSecret);
    private sealed record OrganizationResponse(Guid Id);
    private sealed record ProjectResponse(Guid Id, EnvironmentResponse[] Environments);
    private sealed record EnvironmentResponse(Guid Id, string Key);
    private sealed record FlagResponse(Guid Id);
    private sealed record ApiKeyResponse(Guid Id, string Secret);
    private sealed record EvaluationResultResponse(string FlagKey, JsonElement Value, string Variant, string Reason, int Version);
    private sealed class ThrowingTelemetry : IEvaluationTelemetry
    {
        public bool TryEnqueue(EvaluationEvent evaluation) => throw new InvalidOperationException("Simulated analytics outage");
    }
}

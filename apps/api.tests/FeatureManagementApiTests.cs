using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Switchyard.Api.Tests;

public sealed class FeatureManagementApiTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _factory;

    public FeatureManagementApiTests()
    {
        var connection = Environment.GetEnvironmentVariable("SWITCHYARD_TEST_DATABASE")
            ?? "Host=localhost;Port=54320;Database=switchyard_test;Username=switchyard;Password=local-development-only";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("DATABASE_URL", connection)
            .UseSetting("MigrateOnStart", "true")
            .UseSetting("API_KEY_HASH_KEY", "integration-test-pepper")
            .UseSetting("AI_PROVIDER", "openai")
            .UseSetting("OPENAI_API_KEY", "test-provider-key")
            .UseSetting("OPENAI_MODEL", "test-structured-model")
            .UseSetting("EMAIL_VERIFICATION_FIXED_CODE", "123456")
            .UseSetting("MailOutboxPath", Path.Combine(Path.GetTempPath(), "switchyard-test-mail"))
            .ConfigureServices(services => services.AddHttpClient("ai-provider")
                .ConfigurePrimaryHttpMessageHandler(() => new StubOpenAiHandler())));
    }

    public async Task InitializeAsync()
    {
        _ = _factory.Server;
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Projects_get_default_environments_and_are_isolated_between_tenants()
    {
        var owner = await Register("phase2-owner@example.test", "Phase Two Owner");
        var organizationId = await CreateOrganization(owner, "Railway Labs", "railway-labs");
        var projectResponse = await owner.Post($"/api/organizations/{organizationId}/projects", new { name = "Checkout", key = "checkout", description = "Store experiments" });
        Assert.Equal(HttpStatusCode.Created, projectResponse.StatusCode);
        var project = await projectResponse.Content.ReadFromJsonAsync<ProjectResult>();
        Assert.NotNull(project);
        Assert.Equal(["development", "staging", "production"], project.Environments.Select(x => x.Key).ToArray());

        var outsider = await Register("phase2-outsider@example.test", "Outside User");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"/api/projects/{project.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"/api/projects/{project.Id}/flags")).StatusCode);
    }

    [Fact]
    public async Task Api_key_secret_is_returned_once_hashed_at_rest_and_rotation_revokes_the_old_key()
    {
        var owner = await Register("key-owner@example.test", "Key Owner");
        var project = await CreateProject(owner, "Keys Org", "keys-org");
        var environmentId = project.Environments.Single(x => x.Key == "production").Id;

        var createdResponse = await owner.Post($"/api/environments/{environmentId}/api-keys", new { name = "Production SDK" });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<ApiKeySecretResult>();
        Assert.NotNull(created);
        Assert.StartsWith("sy_sdk_", created.Secret);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.ApiKeys.SingleAsync(x => x.Id == created.Id);
            Assert.DoesNotContain(created.Secret, stored.SecretHash, StringComparison.Ordinal);
            Assert.Equal(64, stored.SecretHash.Length);
        }

        var listJson = await (await owner.Get($"/api/environments/{environmentId}/api-keys")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(created.Secret, listJson, StringComparison.Ordinal);
        Assert.DoesNotContain("secretHash", listJson, StringComparison.OrdinalIgnoreCase);

        var rotatedResponse = await owner.Post($"/api/environments/{environmentId}/api-keys/{created.Id}/rotate", new { });
        Assert.Equal(HttpStatusCode.OK, rotatedResponse.StatusCode);
        var rotated = await rotatedResponse.Content.ReadFromJsonAsync<ApiKeySecretResult>();
        Assert.NotNull(rotated);
        Assert.NotEqual(created.Secret, rotated.Secret);
        await using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.NotNull((await verificationDb.ApiKeys.SingleAsync(x => x.Id == created.Id)).RevokedAt);
    }

    [Fact]
    public async Task Flag_values_are_typed_and_restore_creates_a_new_immutable_version()
    {
        var owner = await Register("flag-owner@example.test", "Flag Owner");
        var project = await CreateProject(owner, "Flags Org", "flags-org");
        var invalid = await owner.Post($"/api/projects/{project.Id}/flags", new { key = "new-checkout", name = "New checkout", description = "", type = "boolean", defaultValue = "true", tags = Array.Empty<string>(), reason = "Initial flag" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var createdResponse = await owner.Post($"/api/projects/{project.Id}/flags", new { key = "new-checkout", name = "New checkout", description = "Checkout experiment", type = "boolean", defaultValue = false, tags = new[] { "checkout" }, reason = "Initial flag" });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var flag = await createdResponse.Content.ReadFromJsonAsync<FlagResult>();
        Assert.NotNull(flag);
        foreach (var sample in new[] { (Key: "text-flag", Type: "string", Json: "\"classic\""), (Key: "number-flag", Type: "number", Json: "42.5"), (Key: "json-flag", Type: "json", Json: "{\"color\":\"indigo\"}") })
        {
            using var document = JsonDocument.Parse(sample.Json);
            var typed = await owner.Post($"/api/projects/{project.Id}/flags", new { key = sample.Key, name = sample.Key, description = "Typed validation", type = sample.Type, defaultValue = document.RootElement.Clone(), tags = Array.Empty<string>(), reason = "Type coverage" });
            Assert.Equal(HttpStatusCode.Created, typed.StatusCode);
        }
        var development = flag.Environments.Single(x => x.Environment == "development");

        var update = await owner.Patch($"/api/flags/{flag.Id}/environments/{development.EnvironmentId}", new { enabled = true, value = true, reason = "Enable experiment" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var versionsResponse = await owner.Get($"/api/flags/{flag.Id}/versions?environmentId={development.EnvironmentId}");
        var versions = await versionsResponse.Content.ReadFromJsonAsync<List<VersionResult>>();
        Assert.NotNull(versions);
        Assert.Equal([2, 1], versions.Select(x => x.Version).ToArray());

        var restore = await owner.Post($"/api/flags/{flag.Id}/versions/{versions.Single(x => x.Version == 1).Id}/restore", new { reason = "Rollback" });
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        versions = await (await owner.Get($"/api/flags/{flag.Id}/versions?environmentId={development.EnvironmentId}")).Content.ReadFromJsonAsync<List<VersionResult>>();
        Assert.NotNull(versions);
        Assert.Equal([3, 2, 1], versions.Select(x => x.Version).ToArray());
        Assert.False(versions[0].Enabled);

        var audit = await (await owner.Get($"/api/organizations/{project.OrganizationId}/audit?limit=100")).Content.ReadFromJsonAsync<List<AuditResult>>();
        Assert.Contains(audit!, x => x.Action == "flag.version.restored");
    }

    [Fact]
    public async Task Ai_copilot_returns_validated_suggest_only_rules_and_audits_without_publishing()
    {
        var owner = await Register("ai-owner@example.test", "AI Owner");
        var project = await CreateProject(owner, "AI Flags Org", "ai-flags-org");
        var created = await owner.Post($"/api/projects/{project.Id}/flags", new
        {
            key = "new-checkout",
            name = "New checkout",
            description = "AI targeting contract",
            type = "boolean",
            defaultValue = false,
            tags = Array.Empty<string>(),
            reason = "Initial flag"
        });
        var flag = await created.Content.ReadFromJsonAsync<FlagResult>();
        Assert.NotNull(flag);
        var development = flag.Environments.Single(item => item.Environment == "development");

        var response = await owner.Post($"/api/organizations/{project.OrganizationId}/ai/targeting-suggestions", new
        {
            flagId = flag.Id,
            environmentId = development.EnvironmentId,
            instruction = "Enable for Pro customers in Mexico."
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"applied\":false", payload, StringComparison.Ordinal);
        Assert.Contains("\"attribute\":\"country\"", payload, StringComparison.Ordinal);

        var detail = await (await owner.Get($"/api/flags/{flag.Id}")).Content.ReadAsStringAsync();
        Assert.Contains("\"rules\":[]", detail, StringComparison.Ordinal);
        var audit = await (await owner.Get($"/api/organizations/{project.OrganizationId}/audit?limit=100"))
            .Content.ReadFromJsonAsync<List<AuditResult>>();
        Assert.Contains(audit!, item => item.Action == "ai.targeting.suggested");
    }

    [Fact]
    public async Task Metrics_are_real_bounded_and_tenant_isolated_and_prometheus_is_scrapeable()
    {
        var owner = await Register("metrics-owner@example.test", "Metrics Owner");
        var project = await CreateProject(owner, "Metrics Org", "metrics-org");
        var created = await owner.Post($"/api/projects/{project.Id}/flags", new { key = "observed-flag", name = "Observed flag", description = "Metrics coverage", type = "boolean", defaultValue = false, tags = Array.Empty<string>(), reason = "Observe" });
        var flag = await created.Content.ReadFromJsonAsync<FlagResult>(); Assert.NotNull(flag);
        var environmentId = flag.Environments.Single(x => x.Environment == "development").EnvironmentId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.EvaluationEvents.AddRange(
                new EvaluationEvent { OrganizationId = project.OrganizationId, ProjectId = project.Id, EnvironmentId = environmentId, FeatureFlagId = flag.Id, FlagKey = "observed-flag", Version = 1, Variant = "default", Reason = "DEFAULT", DurationMs = 4 },
                new EvaluationEvent { OrganizationId = project.OrganizationId, ProjectId = project.Id, EnvironmentId = environmentId, FeatureFlagId = flag.Id, FlagKey = "observed-flag", Version = 1, Variant = "error", Reason = "ERROR", DurationMs = 10, Error = true });
            await db.SaveChangesAsync();
        }

        var metrics = await (await owner.Get($"/api/organizations/{project.OrganizationId}/metrics?hours=999")).Content.ReadFromJsonAsync<MetricsResult>();
        Assert.NotNull(metrics); Assert.Equal(168, metrics.WindowHours); Assert.Equal(2, metrics.Evaluations); Assert.Equal(1, metrics.Errors); Assert.Equal(10, metrics.P95LatencyMs); Assert.Single(metrics.ByFlag);
        var outsider = await Register("metrics-outsider@example.test", "Metrics Outsider");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"/api/organizations/{project.OrganizationId}/metrics")).StatusCode);
        var scrape = await _factory.CreateClient().GetAsync("/internal/metrics"); Assert.Equal(HttpStatusCode.OK, scrape.StatusCode);
        Assert.Contains("target_info", await scrape.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private async Task<BrowserSession> Register(string email, string name)
    {
        var browser = await BrowserSession.Create(_factory.CreateClient());
        var response = await browser.Post("/api/auth/register", new { email, password = "correct-horse-battery", displayName = name });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var verification = await browser.Post("/api/auth/email/verify", new { email, code = "123456" });
        Assert.Equal(HttpStatusCode.OK, verification.StatusCode);
        browser.Capture(verification);
        return browser;
    }

    private static async Task<Guid> CreateOrganization(BrowserSession browser, string name, string slug)
    {
        var response = await browser.Post("/api/organizations", new { name, slug });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrganizationResult>())!.Id;
    }

    private async Task<ProjectResult> CreateProject(BrowserSession browser, string organizationName, string organizationSlug)
    {
        var organizationId = await CreateOrganization(browser, organizationName, organizationSlug);
        var response = await browser.Post($"/api/organizations/{organizationId}/projects", new { name = "Web Store", key = "web-store", description = "Demo store" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProjectResult>())!;
    }

    private sealed record OrganizationResult(Guid Id);
    private sealed record ProjectResult(Guid Id, Guid OrganizationId, EnvironmentResult[] Environments);
    private sealed record EnvironmentResult(Guid Id, string Key);
    private sealed record ApiKeySecretResult(Guid Id, string Secret);
    private sealed record FlagResult(Guid Id, FlagEnvironmentResult[] Environments);
    private sealed record FlagEnvironmentResult(Guid EnvironmentId, string Environment);
    private sealed record VersionResult(Guid Id, int Version, bool Enabled, JsonElement Value);
    private sealed record AuditResult(string Action);
    private sealed record MetricsResult(int WindowHours, long Evaluations, long Errors, double P95LatencyMs, FlagMetricResult[] ByFlag);
    private sealed record FlagMetricResult(string FlagKey, long Evaluations);

    private sealed class StubOpenAiHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/v1/responses", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            var outbound = await request.Content!.ReadAsStringAsync(cancellationToken);
            Assert.Contains("\"json_schema\"", outbound, StringComparison.Ordinal);
            Assert.DoesNotContain("example.test", outbound, StringComparison.Ordinal);
            var suggestion = JsonSerializer.Serialize(new
            {
                summary = "Enable for Pro customers in Mexico.",
                rules = new[]
                {
                    new
                    {
                        priority = 10,
                        name = "Mexico Pro",
                        match = "all",
                        conditions = new object[]
                        {
                            new { attribute = "country", @operator = "equals", value = "MX" },
                            new { attribute = "plan", @operator = "equals", value = "pro" }
                        },
                        value = true,
                        variant = "enabled",
                        percentage = (decimal?)null
                    }
                }
            });
            var body = JsonSerializer.Serialize(new
            {
                output = new[]
                {
                    new { content = new[] { new { type = "output_text", text = suggestion } } }
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }
}

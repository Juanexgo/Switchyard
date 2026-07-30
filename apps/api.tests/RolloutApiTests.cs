using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Switchyard.Worker;
using Xunit;

namespace Switchyard.Api.Tests;

public sealed class RolloutApiTests : IAsyncLifetime
{
    private readonly string _connection;
    private readonly WebApplicationFactory<Program> _factory;

    public RolloutApiTests()
    {
        _connection = Environment.GetEnvironmentVariable("SWITCHYARD_TEST_DATABASE") ?? "Host=localhost;Port=54320;Database=switchyard_test;Username=switchyard;Password=local-development-only";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseSetting("DATABASE_URL", _connection).UseSetting("MigrateOnStart", "true").UseSetting("API_KEY_HASH_KEY", "integration-test-verification-pepper").UseSetting("EMAIL_VERIFICATION_FIXED_CODE", "123456").UseSetting("MailOutboxPath", Path.Combine(Path.GetTempPath(), "switchyard-test-mail")));
    }
    public async Task InitializeAsync() { _ = _factory.Server; await using var scope = _factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); await db.Database.EnsureDeletedAsync(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Gradual_rollout_survives_processor_restart_and_applies_missed_steps_once()
    {
        var scenario = await CreateScenario("gradual");
        var created = await scenario.Owner.Post($"/api/flags/{scenario.FlagId}/environments/{scenario.EnvironmentId}/rollouts", new { mode = "gradual", enabled = true, value = true, expectedVersion = 1, targetPercentage = 100, stepPercentage = 25, stepIntervalSeconds = 1, reason = "Controlled ramp" });
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        var rollout = await created.Content.ReadFromJsonAsync<RolloutResult>(); Assert.NotNull(rollout); Assert.Equal(1, rollout.Revision);

        var clock = new ControlledTimeProvider(DateTimeOffset.UtcNow.AddSeconds(1));
        await using var source = NpgsqlDataSource.Create(_connection);
        var firstProcessor = new RolloutProcessor(source, clock, NullLogger<RolloutProcessor>.Instance);
        Assert.True(await firstProcessor.ProcessOne());
        Assert.False(await firstProcessor.ProcessOne());

        clock.Advance(TimeSpan.FromHours(1));
        var restartedProcessor = new RolloutProcessor(source, clock, NullLogger<RolloutProcessor>.Instance);
        Assert.True(await restartedProcessor.ProcessOne());
        Assert.False(await restartedProcessor.ProcessOne());
        for (var step = 0; step < 2; step++) { clock.Advance(TimeSpan.FromSeconds(2)); Assert.True(await restartedProcessor.ProcessOne()); }

        await using var scope = _factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Rollouts.AsNoTracking().SingleAsync(x => x.Id == rollout.Id);
        Assert.Equal(RolloutStatus.Completed, stored.Status); Assert.Equal(100, stored.CurrentPercentage); Assert.Equal(5, stored.Revision);
        var versions = await db.FlagVersions.Where(x => x.FeatureFlagId == scenario.FlagId && x.EnvironmentId == scenario.EnvironmentId).OrderBy(x => x.Version).ToListAsync();
        Assert.Equal([1, 2, 3, 4, 5], versions.Select(x => x.Version).ToArray()); Assert.True(versions[^1].Enabled); Assert.True(JsonDocument.Parse(versions[^1].ValueJson).RootElement.GetBoolean());
    }

    [Fact]
    public async Task Cancellation_uses_revision_and_timezone_normalization_and_prevents_execution()
    {
        var scenario = await CreateScenario("cancel");
        var starts = DateTimeOffset.UtcNow.AddHours(2).ToOffset(TimeSpan.FromHours(-6));
        var response = await scenario.Owner.Post($"/api/flags/{scenario.FlagId}/environments/{scenario.EnvironmentId}/rollouts", new { mode = "scheduled", enabled = true, value = true, expectedVersion = 1, startAt = starts, reason = "Evening launch" });
        var rollout = await response.Content.ReadFromJsonAsync<RolloutResult>(); Assert.NotNull(rollout); Assert.Equal(TimeSpan.Zero, rollout.StartAtUtc.Offset);
        Assert.Equal(HttpStatusCode.Conflict, (await scenario.Owner.Post($"/api/rollouts/{rollout.Id}/cancel", new { expectedRevision = 99, reason = "stale browser" })).StatusCode);
        var cancelledResponse = await scenario.Owner.Post($"/api/rollouts/{rollout.Id}/cancel", new { expectedRevision = 1, reason = "stop launch" });
        Assert.Equal(HttpStatusCode.OK, cancelledResponse.StatusCode);

        var clock = new ControlledTimeProvider(DateTimeOffset.UtcNow.AddDays(1)); await using var source = NpgsqlDataSource.Create(_connection);
        Assert.False(await new RolloutProcessor(source, clock, NullLogger<RolloutProcessor>.Instance).ProcessOne());
        await using var scope = _factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.FlagVersions.CountAsync(x => x.FeatureFlagId == scenario.FlagId && x.EnvironmentId == scenario.EnvironmentId));
    }

    [Fact]
    public async Task Immediate_rollout_and_rollback_create_versions_without_cross_tenant_access()
    {
        var scenario = await CreateScenario("rollback");
        var created = await scenario.Owner.Post($"/api/flags/{scenario.FlagId}/environments/{scenario.EnvironmentId}/rollouts", new { mode = "immediate", enabled = true, value = true, expectedVersion = 1, reason = "Launch" });
        var rollout = await created.Content.ReadFromJsonAsync<RolloutResult>(); Assert.NotNull(rollout);
        await using var source = NpgsqlDataSource.Create(_connection); var clock = new ControlledTimeProvider(DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.True(await new RolloutProcessor(source, clock, NullLogger<RolloutProcessor>.Instance).ProcessOne());

        var outsider = await Register($"outsider-{Guid.NewGuid():N}@example.test", "Outsider");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"/api/flags/{scenario.FlagId}/environments/{scenario.EnvironmentId}/rollouts")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await scenario.Owner.Post($"/api/rollouts/{rollout.Id}/rollback", new { expectedRevision = 1, reason = "stale rollback" })).StatusCode);
        var rollback = await scenario.Owner.Post($"/api/rollouts/{rollout.Id}/rollback", new { expectedRevision = 2, reason = "Customer impact" });
        Assert.Equal(HttpStatusCode.OK, rollback.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var versions = await db.FlagVersions.Where(x => x.FeatureFlagId == scenario.FlagId && x.EnvironmentId == scenario.EnvironmentId).OrderBy(x => x.Version).ToListAsync();
        Assert.Equal([1, 2, 3], versions.Select(x => x.Version).ToArray()); Assert.False(versions[^1].Enabled); Assert.Equal(RolloutStatus.RolledBack, (await db.Rollouts.SingleAsync(x => x.Id == rollout.Id)).Status);
        Assert.Contains(await db.AuditEvents.ToListAsync(), x => x.Action == "rollout.rolled_back");
    }

    [Fact]
    public async Task Outbox_publication_retries_without_marking_failed_delivery()
    {
        var scenario = await CreateScenario("outbox");
        Guid messageId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.OutboxMessages.Where(x => x.ProcessedAt == null).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ProcessedAt, DateTimeOffset.UtcNow));
            var message = new OutboxMessage { Type = "flag.configuration.updated", PayloadJson = JsonSerializer.Serialize(new { flagId = scenario.FlagId, environmentId = scenario.EnvironmentId, version = 1 }) };
            db.OutboxMessages.Add(message); await db.SaveChangesAsync(); messageId = message.Id;
        }
        await using var source = NpgsqlDataSource.Create(_connection); var publisher = new ControlledPublisher { Fail = true };
        var outbox = new OutboxPublisher(source, publisher, TimeProvider.System, NullLogger<OutboxPublisher>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => outbox.PublishOne());
        await using (var scope = _factory.Services.CreateAsyncScope()) Assert.Null((await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages.SingleAsync(x => x.Id == messageId)).ProcessedAt);
        publisher.Fail = false; Assert.True(await outbox.PublishOne()); Assert.Equal([scenario.EnvironmentId], publisher.Published);
        await using (var scope = _factory.Services.CreateAsyncScope()) Assert.NotNull((await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages.SingleAsync(x => x.Id == messageId)).ProcessedAt);
    }

    [Fact]
    public async Task Empty_outbox_cycle_completes_without_an_active_reader_error()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.OutboxMessages.Where(x => x.ProcessedAt == null).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ProcessedAt, DateTimeOffset.UtcNow));
        }

        await using var source = NpgsqlDataSource.Create(_connection);
        var outbox = new OutboxPublisher(source, new ControlledPublisher(), TimeProvider.System, NullLogger<OutboxPublisher>.Instance);
        Assert.False(await outbox.PublishOne());
    }

    private async Task<Scenario> CreateScenario(string suffix)
    {
        var owner = await Register($"rollout-{suffix}-{Guid.NewGuid():N}@example.test", "Rollout Owner");
        var organization = await (await owner.Post("/api/organizations", new { name = "Rollout Org", slug = $"rollout-{suffix}-{Guid.NewGuid():N}" })).Content.ReadFromJsonAsync<OrganizationResult>();
        var project = await (await owner.Post($"/api/organizations/{organization!.Id}/projects", new { name = "Store", key = "store", description = "Rollout tests" })).Content.ReadFromJsonAsync<ProjectResult>();
        var flag = await (await owner.Post($"/api/projects/{project!.Id}/flags", new { key = "new-checkout", name = "New checkout", description = "Rollout flag", type = "boolean", defaultValue = false, tags = Array.Empty<string>(), reason = "Setup" })).Content.ReadFromJsonAsync<FlagResult>();
        return new(owner, flag!.Id, project.Environments.Single(x => x.Key == "development").Id);
    }
    private async Task<BrowserSession> Register(string email, string name) { var browser = await BrowserSession.Create(_factory.CreateClient()); var response = await browser.Post("/api/auth/register", new { email, password = "correct-horse-battery", displayName = name }); Assert.Equal(HttpStatusCode.Accepted, response.StatusCode); var verification = await browser.Post("/api/auth/email/verify", new { email, code = "123456" }); Assert.Equal(HttpStatusCode.OK, verification.StatusCode); browser.Capture(verification); return browser; }
    private sealed record Scenario(BrowserSession Owner, Guid FlagId, Guid EnvironmentId);
    private sealed record OrganizationResult(Guid Id);
    private sealed record ProjectResult(Guid Id, EnvironmentResult[] Environments);
    private sealed record EnvironmentResult(Guid Id, string Key);
    private sealed record FlagResult(Guid Id);
    private sealed record RolloutResult(Guid Id, long Revision, DateTimeOffset StartAtUtc);
    private sealed class ControlledTimeProvider(DateTimeOffset now) : TimeProvider { private DateTimeOffset _now = now; public override DateTimeOffset GetUtcNow() => _now; public void Advance(TimeSpan duration) => _now += duration; }
    private sealed class ControlledPublisher : IConfigurationPublisher { public bool Fail { get; set; } public List<Guid> Published { get; } = []; public Task Publish(Guid environmentId, DateTimeOffset occurredAt) { if (Fail) throw new InvalidOperationException("Redis unavailable"); Published.Add(environmentId); return Task.CompletedTask; } }
}

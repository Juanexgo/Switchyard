using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Switchyard.Api.Tests;

public sealed class GitHubIntegrationApiTests : IAsyncLifetime
{
    private const string WebhookSecret = "github-webhook-integration-test-secret";
    private readonly WebApplicationFactory<Program> _factory;

    public GitHubIntegrationApiTests()
    {
        var connection = Environment.GetEnvironmentVariable("SWITCHYARD_TEST_DATABASE")
            ?? "Host=localhost;Port=54320;Database=switchyard_test;Username=switchyard;Password=local-development-only";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("DATABASE_URL", connection)
            .UseSetting("MigrateOnStart", "true")
            .UseSetting("EMAIL_VERIFICATION_FIXED_CODE", "123456")
            .UseSetting("API_KEY_HASH_KEY", "github-integration-test-pepper")
            .UseSetting("GITHUB_WEBHOOK_SECRET", WebhookSecret)
            .UseSetting("GITHUB_CALLBACK_URL", "http://localhost:3000/integrations/github/callback")
            .UseSetting("MailOutboxPath", Path.Combine(Path.GetTempPath(), "switchyard-test-mail"))
            .ConfigureServices(services =>
                services.AddSingleton<IGitHubAppClient>(new StubGitHubAppClient())));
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
    public async Task Owner_connects_verified_installation_maps_repository_and_tenant_isolation_holds()
    {
        var owner = await Register("github-owner@example.test", "GitHub Owner");
        var organizationId = await CreateOrganization(owner, "Connected Workspace", "connected-workspace");
        var projectResponse = await owner.Post($"/api/organizations/{organizationId}/projects", new
        {
            name = "Checkout",
            key = "checkout",
            description = "Repository mapping target"
        });
        var projectId = JsonDocument.Parse(await projectResponse.Content.ReadAsStringAsync())
            .RootElement.GetProperty("id").GetGuid();

        var status = await owner.Get($"/api/organizations/{organizationId}/integrations/github");
        var statusJson = await status.Content.ReadAsStringAsync();
        Assert.Contains("\"configured\":true", statusJson, StringComparison.Ordinal);
        Assert.Contains("\"appSlug\":\"switchyard-tests\"", statusJson, StringComparison.Ordinal);

        var setup = await owner.Post($"/api/organizations/{organizationId}/integrations/github/setup", new { });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        using var setupJson = JsonDocument.Parse(await setup.Content.ReadAsStringAsync());
        var installUrl = new Uri(setupJson.RootElement.GetProperty("installUrl").GetString()!);
        var state = QueryHelpers.ParseQuery(installUrl.Query)["state"].ToString();
        var authorizeUrl = new Uri(setupJson.RootElement.GetProperty("authorizeUrl").GetString()!);
        Assert.Equal(state, QueryHelpers.ParseQuery(authorizeUrl.Query)["state"].ToString());
        Assert.True(state.Length >= 40);

        var completed = await owner.Post($"/api/organizations/{organizationId}/integrations/github/complete", new
        {
            state,
            code = "verified-user-code",
            installationId = (long?)null
        });
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var completedPayload = await completed.Content.ReadAsStringAsync();
        Assert.Contains("\"accountLogin\":\"switchyard-labs\"", completedPayload, StringComparison.Ordinal);
        Assert.DoesNotContain("verified-user-code", completedPayload, StringComparison.Ordinal);
        Assert.DoesNotContain("installation-access-token", completedPayload, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post(
            $"/api/organizations/{organizationId}/integrations/github/complete",
            new { state, code = "replay", installationId = 4815 })).StatusCode);

        using var completedJson = JsonDocument.Parse(completedPayload);
        var connectionId = completedJson.RootElement.GetProperty("id").GetGuid();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.GitHubRepositories
                .Where(item => item.GitHubInstallationId == connectionId)
                .ExecuteDeleteAsync();
        }
        var synchronized = await owner.Post(
            $"/api/organizations/{organizationId}/integrations/github/installations/{connectionId}/sync",
            new { });
        Assert.Equal(HttpStatusCode.OK, synchronized.StatusCode);

        var integration = await owner.Get($"/api/organizations/{organizationId}/integrations/github");
        using var integrationJson = JsonDocument.Parse(await integration.Content.ReadAsStringAsync());
        var repository = integrationJson.RootElement.GetProperty("connections")[0].GetProperty("repositories")
            .EnumerateArray()
            .Single(item => item.GetProperty("fullName").GetString() == "switchyard-labs/storefront");
        var repositoryId = repository.GetProperty("id").GetGuid();
        Assert.Equal("switchyard-labs/storefront", repository.GetProperty("fullName").GetString());
        var mapping = await owner.Patch(
            $"/api/organizations/{organizationId}/integrations/github/repositories/{repositoryId}",
            new { projectId });
        Assert.Equal(HttpStatusCode.OK, mapping.StatusCode);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.GitHubRepositories.SingleAsync(item => item.Id == repositoryId);
            Assert.Equal(projectId, stored.ProjectId);
            var setupState = await db.GitHubSetupStates.SingleAsync();
            Assert.NotEqual(state, setupState.TokenHash);
            Assert.Equal(64, setupState.TokenHash.Length);
            Assert.NotNull(setupState.UsedAt);
            Assert.Contains(await db.AuditEvents.ToListAsync(), item => item.Action == "github.installation.connected");
            Assert.Contains(await db.AuditEvents.ToListAsync(), item => item.Action == "github.repository.mapped");
        }

        var outsider = await Register("github-outsider@example.test", "GitHub Outsider");
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.Get($"/api/organizations/{organizationId}/integrations/github")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.Patch(
                $"/api/organizations/{organizationId}/integrations/github/repositories/{repositoryId}",
                new { projectId })).StatusCode);
    }

    [Fact]
    public async Task Signed_webhook_is_idempotent_updates_repository_and_rejects_invalid_signature()
    {
        var owner = await Register("github-webhook@example.test", "Webhook Owner");
        var organizationId = await CreateOrganization(owner, "Webhook Workspace", "webhook-workspace");
        await Connect(owner, organizationId);
        const string body = """
        {
          "ref": "refs/heads/main",
          "installation": { "id": 4815 },
          "repository": {
            "id": 9001,
            "name": "storefront",
            "full_name": "switchyard-labs/storefront",
            "html_url": "https://github.com/switchyard-labs/storefront",
            "default_branch": "main",
            "private": true,
            "archived": false,
            "pushed_at": "2026-07-30T05:00:00Z",
            "owner": { "login": "switchyard-labs" }
          },
          "sender": { "login": "release-engineer" }
        }
        """;
        var signature = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(WebhookSecret),
            Encoding.UTF8.GetBytes(body)));

        var valid = WebhookRequest(body, signature, "delivery-github-1");
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().SendAsync(valid)).StatusCode);
        var replay = WebhookRequest(body, signature, "delivery-github-1");
        var replayResponse = await _factory.CreateClient().SendAsync(replay);
        Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
        Assert.Contains("\"duplicate\":true", await replayResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var invalid = WebhookRequest(body, "sha256=00", "delivery-github-2");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().SendAsync(invalid)).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await db.GitHubWebhookDeliveries.ToListAsync());
        Assert.Contains(await db.AuditEvents.ToListAsync(), item => item.Action == "github.webhook.push");
        Assert.Equal(
            DateTimeOffset.Parse("2026-07-30T05:00:00Z"),
            (await db.GitHubRepositories.SingleAsync(item => item.RepositoryId == 9001)).PushedAt);
    }

    [Fact]
    public void Webhook_signature_matches_GitHub_documented_SHA256_vector()
    {
        Assert.True(GitHubIntegrationEndpoints.ValidateWebhookSignature(
            "It's a Secret to Everybody",
            "Hello, World!",
            "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17"));
        Assert.False(GitHubIntegrationEndpoints.ValidateWebhookSignature(
            "It's a Secret to Everybody",
            "tampered",
            "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17"));
    }

    private HttpRequestMessage WebhookRequest(string body, string signature, string delivery)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/integrations/github/webhooks")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Hub-Signature-256", signature);
        request.Headers.Add("X-GitHub-Delivery", delivery);
        request.Headers.Add("X-GitHub-Event", "push");
        return request;
    }

    private async Task Connect(BrowserSession owner, Guid organizationId)
    {
        var setup = await owner.Post($"/api/organizations/{organizationId}/integrations/github/setup", new { });
        using var setupJson = JsonDocument.Parse(await setup.Content.ReadAsStringAsync());
        var installUrl = new Uri(setupJson.RootElement.GetProperty("installUrl").GetString()!);
        var state = QueryHelpers.ParseQuery(installUrl.Query)["state"].ToString();
        var response = await owner.Post($"/api/organizations/{organizationId}/integrations/github/complete", new
        {
            state,
            code = "verified-user-code",
            installationId = 4815
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<BrowserSession> Register(string email, string name)
    {
        var browser = await BrowserSession.Create(_factory.CreateClient());
        Assert.Equal(HttpStatusCode.Accepted,
            (await browser.Post("/api/auth/register", new { email, password = "correct-horse-battery", displayName = name })).StatusCode);
        var verification = await browser.Post("/api/auth/email/verify", new { email, code = "123456" });
        Assert.Equal(HttpStatusCode.OK, verification.StatusCode);
        browser.Capture(verification);
        return browser;
    }

    private static async Task<Guid> CreateOrganization(BrowserSession browser, string name, string slug)
    {
        var response = await browser.Post("/api/organizations", new { name, slug });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private sealed class StubGitHubAppClient : IGitHubAppClient
    {
        public bool Configured => true;
        public string AppSlug => "switchyard-tests";

        public Task<GitHubInstallationSnapshot?> VerifyInstallationAsync(
            string code,
            long? installationId,
            CancellationToken cancellationToken)
        {
            Assert.Equal("verified-user-code", code);
            if (installationId is not null) Assert.Equal(4815, installationId);
            return Task.FromResult<GitHubInstallationSnapshot?>(new(
                installationId ?? 4815,
                777,
                "switchyard-labs",
                "Organization",
                "selected",
                "active"));
        }

        public Task<IReadOnlyList<GitHubRepositorySnapshot>> ListRepositoriesAsync(
            long installationId,
            CancellationToken cancellationToken)
        {
            Assert.Equal(4815, installationId);
            IReadOnlyList<GitHubRepositorySnapshot> repositories =
            [
                new(
                    9001,
                    "switchyard-labs",
                    "storefront",
                    "switchyard-labs/storefront",
                    "https://github.com/switchyard-labs/storefront",
                    "main",
                    true,
                    false,
                    DateTimeOffset.Parse("2026-07-29T05:00:00Z")),
                new(
                    9002,
                    "switchyard-labs",
                    "api",
                    "switchyard-labs/api",
                    "https://github.com/switchyard-labs/api",
                    "main",
                    false,
                    false,
                    null)
            ];
            return Task.FromResult(repositories);
        }
    }
}

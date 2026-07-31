using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Switchyard.Api.Tests;

public sealed class FoundationApiTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _factory;

    public FoundationApiTests()
    {
        var connection = Environment.GetEnvironmentVariable("SWITCHYARD_TEST_DATABASE")
            ?? "Host=localhost;Port=54320;Database=switchyard_test;Username=switchyard;Password=local-development-only";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("DATABASE_URL", connection)
            .UseSetting("MigrateOnStart", "true")
            .UseSetting("EMAIL_VERIFICATION_FIXED_CODE", "123456")
            .UseSetting("API_KEY_HASH_KEY", "integration-test-verification-pepper")
            .UseSetting("STRIPE_WEBHOOK_SECRET", "test-webhook-secret")
            .UseSetting("AI_PROVIDER", "openai")
            .UseSetting("MailOutboxPath", Path.Combine(Path.GetTempPath(), "switchyard-test-mail")));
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
    public async Task Registration_creates_a_revocable_session_and_logout_invalidates_it()
    {
        var client = _factory.CreateClient();
        var browser = await BrowserSession.Create(client);
        var response = await browser.Post("/api/auth/register", new { email = "owner@example.test", password = "correct-horse-battery", displayName = "Owner" });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.DoesNotContain("developmentCode", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.Get("/api/auth/me")).StatusCode);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var challenge = await db.EmailVerificationChallenges.SingleAsync();
            Assert.DoesNotContain("123456", challenge.CodeHash, StringComparison.Ordinal);
            Assert.Equal(64, challenge.CodeHash.Length);
        }
        var verification = await browser.Post("/api/auth/email/verify", new { email = "owner@example.test", code = "123456" });
        Assert.Equal(HttpStatusCode.OK, verification.StatusCode);
        browser.Capture(verification);
        Assert.Equal(HttpStatusCode.OK, (await browser.Get("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Post("/api/auth/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.Get("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Profile_update_is_validated_persisted_and_audited()
    {
        var owner = await Register("profile-owner@example.test", "Profile Owner");
        var created = await owner.Post("/api/organizations", new { name = "Profile Tenant", slug = "profile-tenant" });
        var organization = await created.Content.ReadFromJsonAsync<CreatedOrganization>();
        Assert.NotNull(organization);

        var updated = await owner.Patch("/api/auth/me", new { displayName = "Release Operator" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Contains("\"displayName\":\"Release Operator\"", await updated.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("\"displayName\":\"Release Operator\"", await (await owner.Get("/api/auth/me")).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Patch("/api/auth/me", new { displayName = " " })).StatusCode);

        var anonymous = await BrowserSession.Create(_factory.CreateClient());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.Patch("/api/auth/me", new { displayName = "Intruder" })).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = await db.AuditEvents.SingleAsync(item =>
            item.OrganizationId == organization.Id && item.Action == "user.profile.updated");
        Assert.Contains("Profile Owner", audit.DiffJson, StringComparison.Ordinal);
        Assert.Contains("Release Operator", audit.DiffJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Foreign_tenant_resource_is_not_disclosed()
    {
        var owner = await Register("owner2@example.test", "Owner Two");
        var created = await owner.Post("/api/organizations", new { name = "Tenant Alpha", slug = "tenant-alpha" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var organization = await created.Content.ReadFromJsonAsync<CreatedOrganization>();
        Assert.NotNull(organization);

        var outsider = await Register("outsider@example.test", "Outsider");
        var response = await outsider.Get($"/api/organizations/{organization.Id}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var assessment = await outsider.Post($"/api/organizations/{organization.Id}/security/assessments",
            new { engagementName = "Unauthorized assessment", targetId = "demo-store", authorizationConfirmed = true });
        Assert.Equal(HttpStatusCode.NotFound, assessment.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"/api/organizations/{organization.Id}/ai/status")).StatusCode);
    }

    [Fact]
    public async Task Organization_starts_on_community_and_hosted_checkout_fails_closed_without_provider_credentials()
    {
        var owner = await Register("billing-owner@example.test", "Billing Owner");
        var created = await owner.Post("/api/organizations", new { name = "Billing Tenant", slug = "billing-tenant" });
        var organization = await created.Content.ReadFromJsonAsync<CreatedOrganization>();
        Assert.NotNull(organization);
        var summary = await owner.Get($"/api/organizations/{organization.Id}/billing");
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
        Assert.Contains("\"plan\":\"community\"", await summary.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var plans = await owner.Get("/api/billing/plans");
        var plansJson = await plans.Content.ReadAsStringAsync();
        Assert.Contains("\"id\":\"community\"", plansJson, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"pro\"", plansJson, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"business\"", plansJson, StringComparison.Ordinal);
        var aiStatus = await owner.Get($"/api/organizations/{organization.Id}/ai/status");
        Assert.Contains("\"configured\":false", await aiStatus.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var checkout = await owner.Post($"/api/organizations/{organization.Id}/billing/checkout", new { plan = "pro" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, checkout.StatusCode);
    }

    [Fact]
    public async Task Signed_billing_webhook_activates_subscription_once()
    {
        var owner = await Register("webhook-owner@example.test", "Webhook Owner");
        var created = await owner.Post("/api/organizations", new { name = "Webhook Tenant", slug = "webhook-tenant" });
        var organization = await created.Content.ReadFromJsonAsync<CreatedOrganization>();
        Assert.NotNull(organization);
        var body = JsonSerializer.Serialize(new
        {
            id = "evt_switchyard_test",
            type = "checkout.session.completed",
            data = new { @object = new { client_reference_id = organization.Id, customer = "cus_test", subscription = "sub_test", status = "complete", metadata = new { plan = "business" } } }
        });
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes("test-webhook-secret"),
            Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/billing/webhooks/stripe")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Stripe-Signature", $"t={timestamp},v1={signature}");
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().SendAsync(request)).StatusCode);

        var summary = await owner.Get($"/api/organizations/{organization.Id}/billing");
        Assert.Contains("\"plan\":\"business\"", await summary.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<AppDbContext>().BillingWebhookEvents.ToListAsync());
    }

    [Fact]
    public async Task Invitation_policy_covers_all_membership_roles()
    {
        var owner = await Register("owner3@example.test", "Owner Three");
        var created = await owner.Post("/api/organizations", new { name = "Tenant Beta", slug = "tenant-beta" });
        var organization = await created.Content.ReadFromJsonAsync<CreatedOrganization>();
        Assert.NotNull(organization);

        var admin = await Register("admin@example.test", "Admin");
        var developer = await Register("developer@example.test", "Developer");
        var viewer = await Register("viewer@example.test", "Viewer");
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = await db.Users.Where(x => x.NormalizedEmail != "OWNER3@EXAMPLE.TEST").ToDictionaryAsync(x => x.NormalizedEmail);
            db.Memberships.AddRange(
                new Membership { OrganizationId = organization.Id, UserId = users["ADMIN@EXAMPLE.TEST"].Id, Role = MembershipRole.Admin },
                new Membership { OrganizationId = organization.Id, UserId = users["DEVELOPER@EXAMPLE.TEST"].Id, Role = MembershipRole.Developer },
                new Membership { OrganizationId = organization.Id, UserId = users["VIEWER@EXAMPLE.TEST"].Id, Role = MembershipRole.Viewer });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Created, (await owner.Post($"/api/organizations/{organization.Id}/invitations", new { email = "owner-invite@example.test", role = "developer" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.Post($"/api/organizations/{organization.Id}/invitations", new { email = "admin-invite@example.test", role = "viewer" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await developer.Post($"/api/organizations/{organization.Id}/invitations", new { email = "developer-invite@example.test", role = "viewer" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post($"/api/organizations/{organization.Id}/invitations", new { email = "viewer-invite@example.test", role = "developer" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await developer.Post($"/api/organizations/{organization.Id}/security/assessments",
            new { engagementName = "Developer assessment", targetId = "demo-store", authorizationConfirmed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await developer.Post($"/api/organizations/{organization.Id}/billing/checkout",
            new { plan = "pro" })).StatusCode);
    }

    [Fact]
    public async Task Owner_can_manage_pending_invitations_and_remove_members_without_removing_last_owner()
    {
        var owner = await Register("lifecycle-owner@example.test", "Lifecycle Owner");
        var created = await owner.Post("/api/organizations", new { name = "Lifecycle Tenant", slug = "lifecycle-tenant" });
        var organization = await created.Content.ReadFromJsonAsync<CreatedOrganization>();
        Assert.NotNull(organization);

        var invited = await owner.Post($"/api/organizations/{organization.Id}/invitations", new { email = "pending@example.test", role = "developer" });
        Assert.Equal(HttpStatusCode.Created, invited.StatusCode);
        var invitation = await invited.Content.ReadFromJsonAsync<CreatedInvitation>();
        Assert.NotNull(invitation);

        var pending = await owner.Get($"/api/organizations/{organization.Id}/invitations");
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        Assert.Single((await pending.Content.ReadFromJsonAsync<List<CreatedInvitation>>())!);
        Assert.Equal(HttpStatusCode.OK, (await owner.Post($"/api/organizations/{organization.Id}/invitations/{invitation.Id}/resend", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/organizations/{organization.Id}/invitations/{invitation.Id}")).StatusCode);
        Assert.Empty((await (await owner.Get($"/api/organizations/{organization.Id}/invitations")).Content.ReadFromJsonAsync<List<CreatedInvitation>>())!);

        var teammate = await Register("removable@example.test", "Removable Member");
        Guid teammateId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            teammateId = await db.Users.Where(x => x.NormalizedEmail == "REMOVABLE@EXAMPLE.TEST").Select(x => x.Id).SingleAsync();
            db.Memberships.Add(new Membership { OrganizationId = organization.Id, UserId = teammateId, Role = MembershipRole.Developer });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/organizations/{organization.Id}/members/{teammateId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Delete($"/api/organizations/{organization.Id}/members/{(await CurrentUserId("LIFECYCLE-OWNER@EXAMPLE.TEST"))}")).StatusCode);
    }

    [Fact]
    public async Task Account_lockout_is_persistent_and_does_not_accept_the_correct_password_during_lockout()
    {
        _ = await Register("lockout@example.test", "Lockout User");
        var attacker = await BrowserSession.Create(_factory.CreateClient());
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await attacker.Post("/api/auth/login", new { email = "lockout@example.test", password = "definitely-wrong-password" })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await attacker.Post("/api/auth/login", new { email = "lockout@example.test", password = "correct-horse-battery" })).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(x => x.NormalizedEmail == "LOCKOUT@EXAMPLE.TEST");
        Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task User_can_inspect_revoke_and_secure_sessions_with_an_authenticated_password_change()
    {
        var first = await Register("sessions@example.test", "Session User");
        var second = await BrowserSession.Create(_factory.CreateClient());
        var login = await second.Post("/api/auth/login", new { email = "sessions@example.test", password = "correct-horse-battery" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        second.Capture(login);

        var sessions = await (await second.Get("/api/auth/sessions")).Content.ReadFromJsonAsync<List<CreatedSession>>();
        Assert.NotNull(sessions);
        Assert.Equal(2, sessions.Count);
        var firstSession = sessions.Single(x => !x.Current);
        Assert.Equal(HttpStatusCode.NoContent, (await second.Delete($"/api/auth/sessions/{firstSession.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.Get("/api/auth/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await second.Post("/api/auth/password/change", new { currentPassword = "correct-horse-battery", newPassword = "fresh-secure-phrase-2026" })).StatusCode);
        var third = await BrowserSession.Create(_factory.CreateClient());
        Assert.Equal(HttpStatusCode.Unauthorized, (await third.Post("/api/auth/login", new { email = "sessions@example.test", password = "correct-horse-battery" })).StatusCode);
        var newLogin = await third.Post("/api/auth/login", new { email = "sessions@example.test", password = "fresh-secure-phrase-2026" });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task Mfa_enrollment_blocks_password_only_login_and_recovery_codes_are_one_use()
    {
        var owner = await Register("mfa-owner@example.test", "MFA Owner");
        var created = await owner.Post("/api/organizations", new { name = "MFA Tenant", slug = "mfa-tenant" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var initialStatus = await owner.Get("/api/auth/mfa");
        Assert.Contains("\"enabled\":false", await initialStatus.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.Post("/api/auth/mfa/enrollment", new { currentPassword = "wrong-password-value" })).StatusCode);

        var enrollmentResponse = await owner.Post("/api/auth/mfa/enrollment", new { currentPassword = "correct-horse-battery" });
        Assert.Equal(HttpStatusCode.OK, enrollmentResponse.StatusCode);
        var enrollment = await enrollmentResponse.Content.ReadFromJsonAsync<MfaEnrollmentResult>();
        Assert.NotNull(enrollment);
        Assert.Matches("^[A-Z2-7]{32}$", enrollment.Secret);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.MfaEnrollments.SingleAsync();
            Assert.StartsWith("v1.", stored.SecretCiphertext, StringComparison.Ordinal);
            Assert.DoesNotContain(enrollment.Secret, stored.SecretCiphertext, StringComparison.Ordinal);
        }

        var confirmation = await owner.Post("/api/auth/mfa/enrollment/confirm", new { code = Totp(enrollment.Secret) });
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var recovery = await confirmation.Content.ReadFromJsonAsync<MfaRecoveryResult>();
        Assert.NotNull(recovery);
        Assert.Equal(10, recovery.RecoveryCodes.Count);

        var passwordOnly = await BrowserSession.Create(_factory.CreateClient());
        var login = await passwordOnly.Post("/api/auth/login", new { email = "mfa-owner@example.test", password = "correct-horse-battery" });
        Assert.Equal(HttpStatusCode.Accepted, login.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await passwordOnly.Get("/api/auth/me")).StatusCode);
        var challenge = await login.Content.ReadFromJsonAsync<MfaChallengeResult>();
        Assert.NotNull(challenge);
        Assert.True(challenge.RequiresMfa);

        var completed = await passwordOnly.Post("/api/auth/mfa/verify", new { challengeToken = challenge.ChallengeToken, code = recovery.RecoveryCodes[0] });
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        passwordOnly.Capture(completed);
        Assert.Equal(HttpStatusCode.OK, (await passwordOnly.Get("/api/auth/me")).StatusCode);

        var replay = await BrowserSession.Create(_factory.CreateClient());
        var replayLogin = await replay.Post("/api/auth/login", new { email = "mfa-owner@example.test", password = "correct-horse-battery" });
        var replayChallenge = await replayLogin.Content.ReadFromJsonAsync<MfaChallengeResult>();
        Assert.NotNull(replayChallenge);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.Post("/api/auth/mfa/verify", new { challengeToken = replayChallenge.ChallengeToken, code = recovery.RecoveryCodes[0] })).StatusCode);

        var replacementResponse = await passwordOnly.Post("/api/auth/mfa/recovery-codes", new { currentPassword = "correct-horse-battery", code = Totp(enrollment.Secret) });
        Assert.Equal(HttpStatusCode.OK, replacementResponse.StatusCode);
        var replacement = await replacementResponse.Content.ReadFromJsonAsync<MfaRecoveryResult>();
        Assert.NotNull(replacement);
        Assert.Equal(10, replacement.RecoveryCodes.Count);

        Assert.Equal(HttpStatusCode.NoContent, (await passwordOnly.Delete("/api/auth/mfa", new { currentPassword = "correct-horse-battery", code = replacement.RecoveryCodes[0] })).StatusCode);
        Assert.Contains("\"enabled\":false", await (await passwordOnly.Get("/api/auth/mfa")).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var normalLogin = await replay.Post("/api/auth/login", new { email = "mfa-owner@example.test", password = "correct-horse-battery" });
        Assert.Equal(HttpStatusCode.OK, normalLogin.StatusCode);

        await using var auditScope = _factory.Services.CreateAsyncScope();
        var auditDb = auditScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var actions = await auditDb.AuditEvents.Where(item => item.ResourceType == "user" && item.ActorUser!.NormalizedEmail == "MFA-OWNER@EXAMPLE.TEST")
            .Select(item => item.Action).ToListAsync();
        Assert.Contains("user.mfa.enabled", actions);
        Assert.Contains("user.mfa.recovery_codes.regenerated", actions);
        Assert.Contains("user.mfa.disabled", actions);
    }

    [Fact]
    public void Production_configuration_rejects_demo_or_insecure_values()
    {
        var insecure = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["API_KEY_HASH_KEY"] = "local-development-api-key-pepper-change-me",
            ["SEED_DEMO_DATA"] = "true",
            ["WEB_ORIGINS"] = "http://localhost:3000"
        }).Build();
        Assert.Throws<InvalidOperationException>(() => Program.ValidateProductionConfiguration(insecure));

        var secure = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["API_KEY_HASH_KEY"] = "7pKfd10Xq8aL9uCY6Bv2Nw45Hs3MtRZe",
            ["SEED_DEMO_DATA"] = "false",
            ["WEB_ORIGINS"] = "https://flags.example.com,https://demo.example.com",
            ["DATABASE_URL"] = "Host=private-postgres;Database=switchyard;Username=app;Password=strong-secret;SSL Mode=Require",
            ["REDIS_URL"] = "private-redis:6379,ssl=true",
            ["MIGRATE_ON_START"] = "false",
            ["METRICS_BEARER_TOKEN"] = "m9FY3xg0jVv8Be4rZ6aQ2cN7sT1uW5kP",
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://otel.example.com",
            ["EMAIL_PROVIDER"] = "resend",
            ["RESEND_API_KEY"] = "re_test_configuration_only",
            ["EMAIL_FROM"] = "Switchyard <auth@example.com>",
            ["MFA_ENCRYPTION_KEY"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        }).Build();
        Program.ValidateProductionConfiguration(secure);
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

    private async Task<Guid> CurrentUserId(string normalizedEmail)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.Where(x => x.NormalizedEmail == normalizedEmail).Select(x => x.Id).SingleAsync();
    }

    private sealed record CreatedOrganization(Guid Id);
    private sealed record CreatedInvitation(Guid Id);
    private sealed record CreatedSession(Guid Id, bool Current);
    private sealed record MfaEnrollmentResult(string Secret);
    private sealed record MfaRecoveryResult(List<string> RecoveryCodes);
    private sealed record MfaChallengeResult(bool RequiresMfa, string ChallengeToken);

    private static string Totp(string base32Secret)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var buffer = 0;
        var bitsLeft = 0;
        var secret = new List<byte>();
        foreach (var character in base32Secret)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(character);
            bitsLeft += 5;
            if (bitsLeft < 8) continue;
            secret.Add((byte)(buffer >> (bitsLeft - 8)));
            bitsLeft -= 8;
            buffer &= (1 << bitsLeft) - 1;
        }
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var digest = HMACSHA1.HashData(secret.ToArray(), counter);
        var offset = digest[^1] & 0x0f;
        var value = ((digest[offset] & 0x7f) << 24) | (digest[offset + 1] << 16) | (digest[offset + 2] << 8) | digest[offset + 3];
        return (value % 1_000_000).ToString("D6");
    }
}

internal sealed class BrowserSession(HttpClient client, string csrf)
{
    private string _cookies = $"switchyard.csrf={csrf}";

    public static async Task<BrowserSession> Create(HttpClient client)
    {
        var response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        var cookie = response.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("switchyard.csrf=", StringComparison.Ordinal));
        var value = cookie.Split(';')[0].Split('=', 2)[1];
        return new BrowserSession(client, value);
    }

    public void Capture(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values)) return;
        var session = values.FirstOrDefault(x => x.StartsWith("switchyard.session=", StringComparison.Ordinal));
        if (session is not null) _cookies += "; " + session.Split(';')[0];
    }

    public Task<HttpResponseMessage> Get(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path); request.Headers.Add("Cookie", _cookies); return client.SendAsync(request);
    }

    public Task<HttpResponseMessage> Post<T>(string path, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Cookie", _cookies); request.Headers.Add("X-CSRF-Token", csrf); return client.SendAsync(request);
    }

    public Task<HttpResponseMessage> Patch<T>(string path, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Cookie", _cookies); request.Headers.Add("X-CSRF-Token", csrf); return client.SendAsync(request);
    }

    public Task<HttpResponseMessage> Delete(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, path);
        request.Headers.Add("Cookie", _cookies); request.Headers.Add("X-CSRF-Token", csrf); return client.SendAsync(request);
    }

    public Task<HttpResponseMessage> Delete<T>(string path, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Cookie", _cookies); request.Headers.Add("X-CSRF-Token", csrf); return client.SendAsync(request);
    }
}

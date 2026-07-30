using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Switchyard.Api;

public static class GitHubIntegrationEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/organizations/{organizationId:guid}/integrations/github", Get);
        app.MapPost("/api/organizations/{organizationId:guid}/integrations/github/setup", StartSetup)
            .RequireRateLimiting("github-integration");
        app.MapPost("/api/organizations/{organizationId:guid}/integrations/github/complete", CompleteSetup)
            .RequireRateLimiting("github-integration");
        app.MapPost("/api/organizations/{organizationId:guid}/integrations/github/installations/{connectionId:guid}/sync", Sync)
            .RequireRateLimiting("github-integration");
        app.MapPatch("/api/organizations/{organizationId:guid}/integrations/github/repositories/{repositoryId:guid}", MapRepository);
        app.MapDelete("/api/organizations/{organizationId:guid}/integrations/github/installations/{connectionId:guid}", Disconnect);
        app.MapPost("/api/integrations/github/webhooks", Webhook)
            .RequireRateLimiting("github-webhook");
    }

    private static async Task<IResult> Get(
        Guid organizationId,
        HttpContext context,
        AppDbContext db,
        IGitHubAppClient client,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();

        var connections = await db.GitHubInstallations.AsNoTracking()
            .Where(item => item.OrganizationId == organizationId)
            .OrderBy(item => item.AccountLogin)
            .Select(item => new
            {
                item.Id,
                item.InstallationId,
                item.AccountLogin,
                item.AccountType,
                item.RepositorySelection,
                item.Status,
                item.LastSyncedAt,
                item.CreatedAt,
                manageUrl = $"https://github.com/settings/installations/{item.InstallationId}",
                repositories = item.Repositories.OrderBy(repository => repository.FullName).Select(repository => new
                {
                    repository.Id,
                    repository.RepositoryId,
                    repository.OwnerLogin,
                    repository.Name,
                    repository.FullName,
                    repository.HtmlUrl,
                    repository.DefaultBranch,
                    repository.IsPrivate,
                    repository.IsArchived,
                    repository.IsActive,
                    repository.ProjectId,
                    projectName = repository.Project == null ? null : repository.Project.Name,
                    repository.PushedAt,
                    repository.SyncedAt
                })
            })
            .ToListAsync(cancellationToken);
        var projects = await db.Projects.AsNoTracking()
            .Where(item => item.OrganizationId == organizationId && item.Status == RecordStatus.Active)
            .OrderBy(item => item.Name)
            .Select(item => new { item.Id, item.Name, item.Key })
            .ToListAsync(cancellationToken);

        return Results.Ok(new
        {
            configured = IsConfigured(client, configuration),
            appSlug = client.AppSlug,
            callbackUrl = configuration["GITHUB_CALLBACK_URL"],
            canManage = CanManage(membership.Role),
            permissions = new[] { "Repository metadata: read", "Contents: no access in this phase", "Checks: no access in this phase" },
            connections,
            projects
        });
    }

    private static async Task<IResult> StartSetup(
        Guid organizationId,
        HttpContext context,
        AppDbContext db,
        IGitHubAppClient client,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (!CanManage(membership.Role)) return Program.Forbidden();
        var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
        if (!IsConfigured(client, configuration))
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "GitHub App integration is not configured.",
                detail: "Configure the GitHub App credentials on the API service. Personal access tokens are not accepted.");

        var now = DateTimeOffset.UtcNow;
        var expired = await db.GitHubSetupStates
            .Where(item => item.UserId == membership.UserId && (item.ExpiresAt <= now || item.UsedAt != null))
            .ToListAsync(cancellationToken);
        db.GitHubSetupStates.RemoveRange(expired);
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var setup = new GitHubSetupState
        {
            OrganizationId = organizationId,
            UserId = membership.UserId,
            TokenHash = HashToken(state),
            ExpiresAt = now.AddMinutes(10)
        };
        db.GitHubSetupStates.Add(setup);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new
        {
            installUrl = $"https://github.com/apps/{Uri.EscapeDataString(client.AppSlug)}/installations/new?state={Uri.EscapeDataString(state)}",
            authorizeUrl = QueryHelpers.AddQueryString("https://github.com/login/oauth/authorize", new Dictionary<string, string?>
            {
                ["client_id"] = configuration["GITHUB_CLIENT_ID"],
                ["redirect_uri"] = configuration["GITHUB_CALLBACK_URL"],
                ["state"] = state
            }),
            setup.ExpiresAt
        });
    }

    private static async Task<IResult> CompleteSetup(
        Guid organizationId,
        GitHubCompleteSetupRequest request,
        HttpContext context,
        AppDbContext db,
        IGitHubAppClient client,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (!CanManage(membership.Role)) return Program.Forbidden();
        if (!IsConfigured(client, context.RequestServices.GetRequiredService<IConfiguration>()))
            return Results.Problem(statusCode: 503, title: "GitHub App integration is not configured.");
        if ((request.InstallationId is not null && request.InstallationId <= 0)
            || string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 1_000
            || string.IsNullOrWhiteSpace(request.State) || request.State.Length > 500)
            return Program.Validation("GitHub returned an invalid installation callback.");

        var now = DateTimeOffset.UtcNow;
        var stateHash = HashToken(request.State);
        var setup = await db.GitHubSetupStates.SingleOrDefaultAsync(item =>
            item.TokenHash == stateHash
            && item.OrganizationId == organizationId
            && item.UserId == membership.UserId
            && item.UsedAt == null
            && item.ExpiresAt > now,
            cancellationToken);
        if (setup is null) return Program.Validation("The GitHub setup session is invalid, expired or already used.");

        GitHubInstallationSnapshot? verified;
        IReadOnlyList<GitHubRepositorySnapshot> repositories;
        try
        {
            verified = await client.VerifyInstallationAsync(request.Code, request.InstallationId, cancellationToken);
            if (verified is null)
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "GitHub installation ownership could not be verified.",
                    detail: "The signed-in GitHub user must be able to access the installation.");
            repositories = await client.ListRepositoriesAsync(verified.InstallationId, cancellationToken);
        }
        catch (GitHubProviderException)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "GitHub could not complete the connection.",
                detail: "The provider rejected or could not complete the bounded request. No installation was connected.");
        }

        var existing = await db.GitHubInstallations
            .Include(item => item.Repositories)
            .SingleOrDefaultAsync(item => item.InstallationId == verified.InstallationId, cancellationToken);
        if (existing is not null && existing.OrganizationId != organizationId)
            return Results.Conflict(new { title = "This GitHub installation is already connected to another Switchyard organization." });

        var connection = existing ?? new GitHubInstallation
        {
            OrganizationId = organizationId,
            InstallationId = verified.InstallationId,
            AccountId = verified.AccountId,
            AccountLogin = verified.AccountLogin,
            AccountType = verified.AccountType,
            RepositorySelection = verified.RepositorySelection,
            Status = verified.Status,
            InstalledByUserId = membership.UserId
        };
        if (existing is null) db.GitHubInstallations.Add(connection);
        connection.AccountId = verified.AccountId;
        connection.AccountLogin = verified.AccountLogin;
        connection.AccountType = verified.AccountType;
        connection.RepositorySelection = verified.RepositorySelection;
        connection.Status = verified.Status;
        connection.UpdatedAt = now;
        SyncRepositoryRecords(db, connection, repositories, now);
        setup.UsedAt = now;
        AddAudit(db, organizationId, membership.UserId, "github.installation.connected", "github-installation", connection.Id, new
        {
            connection.InstallationId,
            connection.AccountLogin,
            repositoryCount = repositories.Count
        });
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ConnectionResponse(connection));
    }

    private static async Task<IResult> Sync(
        Guid organizationId,
        Guid connectionId,
        HttpContext context,
        AppDbContext db,
        IGitHubAppClient client,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (!CanManage(membership.Role)) return Program.Forbidden();
        var connection = await db.GitHubInstallations.Include(item => item.Repositories)
            .SingleOrDefaultAsync(item => item.Id == connectionId && item.OrganizationId == organizationId, cancellationToken);
        if (connection is null) return Program.NotFound();
        if (!client.Configured) return Results.Problem(statusCode: 503, title: "GitHub App integration is not configured.");

        IReadOnlyList<GitHubRepositorySnapshot> repositories;
        try
        {
            repositories = await client.ListRepositoriesAsync(connection.InstallationId, cancellationToken);
        }
        catch (GitHubProviderException)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "GitHub repository synchronization failed.",
                detail: "Existing repository mappings were preserved.");
        }
        var now = DateTimeOffset.UtcNow;
        SyncRepositoryRecords(db, connection, repositories, now);
        connection.UpdatedAt = now;
        AddAudit(db, organizationId, membership.UserId, "github.repositories.synchronized", "github-installation", connection.Id, new
        {
            connection.AccountLogin,
            repositoryCount = repositories.Count
        });
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ConnectionResponse(connection));
    }

    private static async Task<IResult> MapRepository(
        Guid organizationId,
        Guid repositoryId,
        GitHubRepositoryMappingRequest request,
        HttpContext context,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (!CanManage(membership.Role)) return Program.Forbidden();
        var repository = await db.GitHubRepositories
            .Include(item => item.GitHubInstallation)
            .SingleOrDefaultAsync(item =>
                item.Id == repositoryId
                && item.GitHubInstallation.OrganizationId == organizationId,
                cancellationToken);
        if (repository is null) return Program.NotFound();
        if (request.ProjectId is not null
            && !await db.Projects.AnyAsync(item =>
                item.Id == request.ProjectId
                && item.OrganizationId == organizationId
                && item.Status == RecordStatus.Active,
                cancellationToken))
            return Program.Validation("Choose an active project from this organization.");

        var before = repository.ProjectId;
        repository.ProjectId = request.ProjectId;
        AddAudit(db, organizationId, membership.UserId, "github.repository.mapped", "github-repository", repository.Id, new
        {
            repository.FullName,
            beforeProjectId = before,
            afterProjectId = request.ProjectId
        });
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new { repository.Id, repository.ProjectId });
    }

    private static async Task<IResult> Disconnect(
        Guid organizationId,
        Guid connectionId,
        HttpContext context,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (!CanManage(membership.Role)) return Program.Forbidden();
        var connection = await db.GitHubInstallations
            .SingleOrDefaultAsync(item => item.Id == connectionId && item.OrganizationId == organizationId, cancellationToken);
        if (connection is null) return Program.NotFound();
        AddAudit(db, organizationId, membership.UserId, "github.installation.disconnected", "github-installation", connection.Id, new
        {
            connection.InstallationId,
            connection.AccountLogin,
            localConnectionRemoved = true,
            githubInstallationRemoved = false
        });
        db.GitHubInstallations.Remove(connection);
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> Webhook(
        HttpContext context,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var secret = configuration["GITHUB_WEBHOOK_SECRET"];
        if (string.IsNullOrWhiteSpace(secret))
            return Results.Problem(statusCode: 503, title: "GitHub webhooks are not configured.");
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(cancellationToken);
        var signature = context.Request.Headers["X-Hub-Signature-256"].ToString();
        if (!ValidateWebhookSignature(secret, body, signature))
            return Results.Problem(statusCode: 401, title: "Invalid GitHub webhook signature.");

        var deliveryId = context.Request.Headers["X-GitHub-Delivery"].ToString().Trim();
        var eventName = context.Request.Headers["X-GitHub-Event"].ToString().Trim().ToLowerInvariant();
        if (deliveryId.Length is < 1 or > 100 || eventName.Length is < 1 or > 100)
            return Program.Validation("GitHub delivery metadata is invalid.");
        if (await db.GitHubWebhookDeliveries.AnyAsync(item => item.DeliveryId == deliveryId, cancellationToken))
            return Results.Ok(new { received = true, duplicate = true });

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return Program.Validation("GitHub webhook payload is invalid.");
        }
        using (document)
        {
            var root = document.RootElement;
            if (!TryInt64(root, "installation", "id", out var installationId))
                return Results.Accepted(value: new { received = true, connected = false });
            var connection = await db.GitHubInstallations.Include(item => item.Repositories)
                .SingleOrDefaultAsync(item => item.InstallationId == installationId, cancellationToken);
            if (connection is null)
                return Results.Accepted(value: new { received = true, connected = false });

            var action = root.TryGetProperty("action", out var actionElement)
                ? actionElement.GetString()?.Trim()[..Math.Min(actionElement.GetString()?.Trim().Length ?? 0, 100)]
                : null;
            long? repositoryId = TryInt64(root, "repository", "id", out var parsedRepositoryId) ? parsedRepositoryId : null;
            db.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
            {
                OrganizationId = connection.OrganizationId,
                DeliveryId = deliveryId,
                Event = eventName,
                Action = action,
                InstallationId = installationId,
                RepositoryId = repositoryId
            });

            var now = DateTimeOffset.UtcNow;
            if (eventName == "installation")
            {
                connection.Status = action switch
                {
                    "suspended" => "suspended",
                    "deleted" => "removed",
                    _ => "active"
                };
                connection.UpdatedAt = now;
                if (action == "deleted")
                    foreach (var repository in connection.Repositories) repository.IsActive = false;
            }
            else if (eventName == "installation_repositories")
            {
                ApplyWebhookRepositories(db, connection, root, "repositories_added", true, now);
                ApplyWebhookRepositories(db, connection, root, "repositories_removed", false, now);
                connection.LastSyncedAt = now;
                connection.UpdatedAt = now;
            }
            else if (eventName is "repository" or "push"
                && root.TryGetProperty("repository", out var repositoryElement))
            {
                var snapshot = RepositorySnapshot(repositoryElement);
                if (snapshot is not null)
                {
                    UpsertRepository(db, connection, snapshot, now).IsActive = action != "deleted";
                    connection.LastSyncedAt = now;
                }
            }

            var sender = root.TryGetProperty("sender", out var senderElement)
                && senderElement.TryGetProperty("login", out var loginElement)
                    ? loginElement.GetString()
                    : null;
            AddAudit(db, connection.OrganizationId, connection.InstalledByUserId, $"github.webhook.{eventName}", "github-installation", connection.Id, new
            {
                deliveryId,
                eventName,
                action,
                repositoryId,
                sender
            }, "Signed GitHub App webhook");
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new { received = true, duplicate = false });
        }
    }

    public static bool ValidateWebhookSignature(string secret, string body, string signature)
    {
        if (string.IsNullOrEmpty(secret) || !signature.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
            var supplied = Convert.FromHexString(signature[7..]);
            return expected.Length == supplied.Length && CryptographicOperations.FixedTimeEquals(expected, supplied);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void SyncRepositoryRecords(
        AppDbContext db,
        GitHubInstallation connection,
        IReadOnlyList<GitHubRepositorySnapshot> repositories,
        DateTimeOffset now)
    {
        var activeIds = repositories.Select(item => item.RepositoryId).ToHashSet();
        foreach (var repository in repositories) UpsertRepository(db, connection, repository, now).IsActive = true;
        foreach (var repository in connection.Repositories.Where(item => !activeIds.Contains(item.RepositoryId)))
            repository.IsActive = false;
        connection.LastSyncedAt = now;
    }

    private static GitHubRepository UpsertRepository(
        AppDbContext db,
        GitHubInstallation connection,
        GitHubRepositorySnapshot snapshot,
        DateTimeOffset now)
    {
        var repository = connection.Repositories.SingleOrDefault(item => item.RepositoryId == snapshot.RepositoryId);
        if (repository is null)
        {
            repository = new GitHubRepository
            {
                RepositoryId = snapshot.RepositoryId,
                OwnerLogin = snapshot.OwnerLogin,
                Name = snapshot.Name,
                FullName = snapshot.FullName,
                HtmlUrl = snapshot.HtmlUrl,
                DefaultBranch = snapshot.DefaultBranch,
                IsPrivate = snapshot.IsPrivate,
                IsArchived = snapshot.IsArchived,
                PushedAt = snapshot.PushedAt
            };
            connection.Repositories.Add(repository);
            db.GitHubRepositories.Add(repository);
        }
        repository.OwnerLogin = snapshot.OwnerLogin;
        repository.Name = snapshot.Name;
        repository.FullName = snapshot.FullName;
        repository.HtmlUrl = snapshot.HtmlUrl;
        repository.DefaultBranch = snapshot.DefaultBranch;
        repository.IsPrivate = snapshot.IsPrivate;
        repository.IsArchived = snapshot.IsArchived;
        repository.PushedAt = snapshot.PushedAt;
        repository.SyncedAt = now;
        return repository;
    }

    private static void ApplyWebhookRepositories(
        AppDbContext db,
        GitHubInstallation connection,
        JsonElement root,
        string property,
        bool active,
        DateTimeOffset now)
    {
        if (!root.TryGetProperty(property, out var values) || values.ValueKind != JsonValueKind.Array) return;
        foreach (var value in values.EnumerateArray())
        {
            var snapshot = RepositorySnapshot(value);
            if (snapshot is not null) UpsertRepository(db, connection, snapshot, now).IsActive = active;
        }
    }

    private static GitHubRepositorySnapshot? RepositorySnapshot(JsonElement repository)
    {
        if (!repository.TryGetProperty("id", out var id)
            || !id.TryGetInt64(out var repositoryId)
            || !repository.TryGetProperty("name", out var nameElement)
            || !repository.TryGetProperty("full_name", out var fullNameElement))
            return null;
        var name = nameElement.GetString()?.Trim() ?? "";
        var fullName = fullNameElement.GetString()?.Trim() ?? "";
        var owner = repository.TryGetProperty("owner", out var ownerElement)
            && ownerElement.TryGetProperty("login", out var loginElement)
                ? loginElement.GetString()?.Trim() ?? ""
                : fullName.Split('/').FirstOrDefault() ?? "";
        var htmlUrl = repository.TryGetProperty("html_url", out var htmlElement)
            ? htmlElement.GetString()?.Trim() ?? $"https://github.com/{fullName}"
            : $"https://github.com/{fullName}";
        var defaultBranch = repository.TryGetProperty("default_branch", out var branchElement)
            ? branchElement.GetString()?.Trim() ?? "main"
            : "main";
        var isPrivate = repository.TryGetProperty("private", out var privateElement) && privateElement.ValueKind == JsonValueKind.True;
        var isArchived = repository.TryGetProperty("archived", out var archivedElement) && archivedElement.ValueKind == JsonValueKind.True;
        DateTimeOffset? pushedAt = null;
        if (repository.TryGetProperty("pushed_at", out var pushedElement)
            && DateTimeOffset.TryParse(pushedElement.GetString(), out var parsedPushedAt))
            pushedAt = parsedPushedAt;
        if (name.Length is < 1 or > 100 || fullName.Length is < 3 or > 201 || owner.Length is < 1 or > 100)
            return null;
        return new(repositoryId, owner, name, fullName, htmlUrl[..Math.Min(htmlUrl.Length, 500)],
            defaultBranch[..Math.Min(defaultBranch.Length, 255)], isPrivate, isArchived, pushedAt);
    }

    private static bool TryInt64(JsonElement root, string parent, string property, out long value)
    {
        value = 0;
        return root.TryGetProperty(parent, out var parentElement)
            && parentElement.TryGetProperty(property, out var valueElement)
            && valueElement.TryGetInt64(out value);
    }

    private static object ConnectionResponse(GitHubInstallation connection) => new
    {
        connection.Id,
        connection.InstallationId,
        connection.AccountLogin,
        connection.AccountType,
        connection.RepositorySelection,
        connection.Status,
        connection.LastSyncedAt,
        repositoryCount = connection.Repositories.Count(item => item.IsActive)
    };

    private static string HashToken(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool CanManage(MembershipRole role) => role is MembershipRole.Owner or MembershipRole.Admin;

    private static bool IsConfigured(IGitHubAppClient client, IConfiguration configuration) =>
        client.Configured
        && !string.IsNullOrWhiteSpace(configuration["GITHUB_WEBHOOK_SECRET"])
        && Uri.TryCreate(configuration["GITHUB_CALLBACK_URL"], UriKind.Absolute, out var callback)
        && callback.Scheme is "http" or "https";

    private static void AddAudit(
        AppDbContext db,
        Guid organizationId,
        Guid actorUserId,
        string action,
        string resourceType,
        Guid resourceId,
        object diff,
        string? reason = null)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = actorUserId,
            Action = action,
            ResourceType = resourceType,
            ResourceId = resourceId,
            DiffJson = JsonSerializer.Serialize(diff),
            Reason = reason
        });
    }
}

public interface IGitHubAppClient
{
    bool Configured { get; }
    string AppSlug { get; }
    Task<GitHubInstallationSnapshot?> VerifyInstallationAsync(string code, long? installationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubRepositorySnapshot>> ListRepositoriesAsync(long installationId, CancellationToken cancellationToken);
}

public sealed class GitHubAppClient(HttpClient httpClient, IConfiguration configuration) : IGitHubAppClient
{
    private const string ApiVersion = "2026-03-10";
    private readonly string _appId = configuration["GITHUB_APP_ID"]?.Trim() ?? "";
    private readonly string _clientId = configuration["GITHUB_CLIENT_ID"]?.Trim() ?? "";
    private readonly string _clientSecret = configuration["GITHUB_CLIENT_SECRET"]?.Trim() ?? "";
    private readonly string _privateKey = ReadPrivateKey(configuration);
    public string AppSlug { get; } = configuration["GITHUB_APP_SLUG"]?.Trim() ?? "";
    public bool Configured => _appId.Length > 0
        && AppSlug.Length > 0
        && _clientId.Length > 0
        && _clientSecret.Length > 0
        && _privateKey.Length > 0;

    public async Task<GitHubInstallationSnapshot?> VerifyInstallationAsync(
        string code,
        long? installationId,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token")
        {
            Content = JsonContent.Create(new { client_id = _clientId, client_secret = _clientSecret, code })
        };
        tokenRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var tokenResponse = await httpClient.SendAsync(tokenRequest, cancellationToken);
        if (!tokenResponse.IsSuccessStatusCode) throw new GitHubProviderException();
        using var tokenPayload = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
        if (!tokenPayload.RootElement.TryGetProperty("access_token", out var tokenElement)
            || string.IsNullOrWhiteSpace(tokenElement.GetString()))
            throw new GitHubProviderException();
        var userToken = tokenElement.GetString()!;
        var resolvedInstallationId = installationId ?? await ResolveInstallationIdAsync(userToken, cancellationToken);
        if (resolvedInstallationId is null) return null;

        using var accessRequest = GitHubRequest(
            HttpMethod.Get,
            $"https://api.github.com/user/installations/{resolvedInstallationId}/repositories?per_page=1",
            userToken);
        using var accessResponse = await httpClient.SendAsync(accessRequest, cancellationToken);
        if (accessResponse.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound)
            return null;
        if (!accessResponse.IsSuccessStatusCode) throw new GitHubProviderException();

        using var installationRequest = GitHubRequest(
            HttpMethod.Get,
            $"https://api.github.com/app/installations/{resolvedInstallationId}",
            CreateAppJwt());
        using var installationResponse = await httpClient.SendAsync(installationRequest, cancellationToken);
        if (!installationResponse.IsSuccessStatusCode) throw new GitHubProviderException();
        using var installation = JsonDocument.Parse(await installationResponse.Content.ReadAsStringAsync(cancellationToken));
        var root = installation.RootElement;
        if (!root.TryGetProperty("id", out var idElement)
            || !idElement.TryGetInt64(out var verifiedId)
            || verifiedId != resolvedInstallationId
            || !root.TryGetProperty("account", out var account)
            || !account.TryGetProperty("id", out var accountIdElement)
            || !accountIdElement.TryGetInt64(out var accountId)
            || !account.TryGetProperty("login", out var loginElement))
            throw new GitHubProviderException();
        var accountLogin = loginElement.GetString()?.Trim() ?? "";
        var accountType = account.TryGetProperty("type", out var typeElement) ? typeElement.GetString()?.Trim() ?? "Unknown" : "Unknown";
        var selection = root.TryGetProperty("repository_selection", out var selectionElement) ? selectionElement.GetString()?.Trim() ?? "selected" : "selected";
        var status = root.TryGetProperty("suspended_at", out var suspendedElement) && suspendedElement.ValueKind != JsonValueKind.Null
            ? "suspended"
            : "active";
        if (accountLogin.Length is < 1 or > 100) throw new GitHubProviderException();
        return new(verifiedId, accountId, accountLogin, accountType[..Math.Min(accountType.Length, 40)],
            selection[..Math.Min(selection.Length, 20)], status);
    }

    private async Task<long?> ResolveInstallationIdAsync(string userToken, CancellationToken cancellationToken)
    {
        if (!long.TryParse(_appId, out var appId)) throw new GitHubProviderException();
        using var request = GitHubRequest(
            HttpMethod.Get,
            "https://api.github.com/user/installations?per_page=100",
            userToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new GitHubProviderException();
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!payload.RootElement.TryGetProperty("installations", out var installations)
            || installations.ValueKind != JsonValueKind.Array)
            throw new GitHubProviderException();
        var matches = installations.EnumerateArray()
            .Where(item => item.TryGetProperty("app_id", out var appIdElement)
                && appIdElement.TryGetInt64(out var candidateAppId)
                && candidateAppId == appId
                && item.TryGetProperty("id", out var idElement)
                && idElement.TryGetInt64(out _))
            .Select(item => item.GetProperty("id").GetInt64())
            .Distinct()
            .Take(2)
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public async Task<IReadOnlyList<GitHubRepositorySnapshot>> ListRepositoriesAsync(
        long installationId,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        using var tokenRequest = GitHubRequest(
            HttpMethod.Post,
            $"https://api.github.com/app/installations/{installationId}/access_tokens",
            CreateAppJwt());
        // Metadata read is implicit for GitHub App installations and cannot be
        // narrowed explicitly in the access-token request. Omitting permissions
        // grants only the app registration's existing least-privilege scope.
        using var tokenResponse = await httpClient.SendAsync(tokenRequest, cancellationToken);
        if (!tokenResponse.IsSuccessStatusCode) throw new GitHubProviderException();
        using var tokenPayload = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
        if (!tokenPayload.RootElement.TryGetProperty("token", out var tokenElement)
            || string.IsNullOrWhiteSpace(tokenElement.GetString()))
            throw new GitHubProviderException();
        var installationToken = tokenElement.GetString()!;

        var repositories = new List<GitHubRepositorySnapshot>();
        for (var page = 1; page <= 20; page++)
        {
            using var repositoriesRequest = GitHubRequest(
                HttpMethod.Get,
                $"https://api.github.com/installation/repositories?per_page=100&page={page}",
                installationToken);
            using var repositoriesResponse = await httpClient.SendAsync(repositoriesRequest, cancellationToken);
            if (!repositoriesResponse.IsSuccessStatusCode) throw new GitHubProviderException();
            using var payload = JsonDocument.Parse(await repositoriesResponse.Content.ReadAsStringAsync(cancellationToken));
            if (!payload.RootElement.TryGetProperty("repositories", out var values)
                || values.ValueKind != JsonValueKind.Array)
                throw new GitHubProviderException();
            var count = 0;
            foreach (var value in values.EnumerateArray())
            {
                count++;
                var repository = RepositoryFromProvider(value);
                if (repository is not null) repositories.Add(repository);
            }
            if (count < 100) break;
        }
        return repositories;
    }

    private HttpRequestMessage GitHubRequest(HttpMethod method, string url, string bearer)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", ApiVersion);
        request.Headers.UserAgent.ParseAdd("Switchyard-GitHub-App/0.1");
        return request;
    }

    private string CreateAppJwt()
    {
        if (!long.TryParse(_appId, out var appId)) throw new GitHubProviderException();
        var now = DateTimeOffset.UtcNow;
        var header = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var payload = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iat = now.AddSeconds(-30).ToUnixTimeSeconds(),
            exp = now.AddMinutes(9).ToUnixTimeSeconds(),
            iss = appId
        }));
        var unsigned = $"{header}.{payload}";
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(_privateKey);
            var signature = rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return $"{unsigned}.{WebEncoders.Base64UrlEncode(signature)}";
        }
        catch (CryptographicException)
        {
            throw new GitHubProviderException();
        }
    }

    private void EnsureConfigured()
    {
        if (!Configured) throw new GitHubProviderException();
    }

    private static GitHubRepositorySnapshot? RepositoryFromProvider(JsonElement repository)
    {
        if (!repository.TryGetProperty("id", out var idElement)
            || !idElement.TryGetInt64(out var id)
            || !repository.TryGetProperty("name", out var nameElement)
            || !repository.TryGetProperty("full_name", out var fullNameElement)
            || !repository.TryGetProperty("owner", out var ownerElement)
            || !ownerElement.TryGetProperty("login", out var ownerLoginElement))
            return null;
        var name = nameElement.GetString()?.Trim() ?? "";
        var fullName = fullNameElement.GetString()?.Trim() ?? "";
        var owner = ownerLoginElement.GetString()?.Trim() ?? "";
        var htmlUrl = repository.TryGetProperty("html_url", out var htmlElement) ? htmlElement.GetString()?.Trim() ?? "" : "";
        var branch = repository.TryGetProperty("default_branch", out var branchElement) ? branchElement.GetString()?.Trim() ?? "main" : "main";
        var isPrivate = repository.TryGetProperty("private", out var privateElement) && privateElement.ValueKind == JsonValueKind.True;
        var isArchived = repository.TryGetProperty("archived", out var archivedElement) && archivedElement.ValueKind == JsonValueKind.True;
        DateTimeOffset? pushedAt = null;
        if (repository.TryGetProperty("pushed_at", out var pushedElement)
            && DateTimeOffset.TryParse(pushedElement.GetString(), out var parsedPushedAt))
            pushedAt = parsedPushedAt;
        if (name.Length is < 1 or > 100 || fullName.Length is < 3 or > 201 || owner.Length is < 1 or > 100
            || !Uri.TryCreate(htmlUrl, UriKind.Absolute, out var parsedUrl) || parsedUrl.Host != "github.com")
            return null;
        return new(id, owner, name, fullName, htmlUrl[..Math.Min(htmlUrl.Length, 500)],
            branch[..Math.Min(branch.Length, 255)], isPrivate, isArchived, pushedAt);
    }

    private static string ReadPrivateKey(IConfiguration configuration)
    {
        var encoded = configuration["GITHUB_PRIVATE_KEY_BASE64"];
        if (!string.IsNullOrWhiteSpace(encoded))
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(encoded.Trim()));
            }
            catch (FormatException)
            {
                return "";
            }
        }
        return (configuration["GITHUB_PRIVATE_KEY"] ?? "").Replace("\\n", "\n", StringComparison.Ordinal);
    }
}

public sealed class GitHubProviderException : Exception;
public sealed record GitHubCompleteSetupRequest(string State, string Code, long? InstallationId);
public sealed record GitHubRepositoryMappingRequest(Guid? ProjectId);
public sealed record GitHubInstallationSnapshot(
    long InstallationId,
    long AccountId,
    string AccountLogin,
    string AccountType,
    string RepositorySelection,
    string Status);
public sealed record GitHubRepositorySnapshot(
    long RepositoryId,
    string OwnerLogin,
    string Name,
    string FullName,
    string HtmlUrl,
    string DefaultBranch,
    bool IsPrivate,
    bool IsArchived,
    DateTimeOffset? PushedAt);

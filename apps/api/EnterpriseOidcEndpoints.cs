using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Switchyard.Api;

public sealed record EnterpriseOidcConfigurationRequest(
    string? DisplayName,
    string? Issuer,
    string? ClientId,
    string? ClientSecret,
    string? TokenEndpointAuthMethod,
    IReadOnlyList<string>? AllowedDomains,
    string? AccessMode,
    bool AutoProvision,
    string? DefaultRole,
    string? RoleClaim,
    IReadOnlyList<string>? AdminClaimValues,
    IReadOnlyList<string>? DeveloperClaimValues,
    IReadOnlyList<string>? BreakGlassEmails);

public sealed record OidcStartRequest(string? OrganizationSlug);

public sealed record OidcProviderView(
    bool Configured,
    Guid Id,
    string DisplayName,
    string Issuer,
    string ClientId,
    string TokenEndpointAuthMethod,
    IReadOnlyList<string> AllowedDomains,
    string AccessMode,
    bool AutoProvision,
    string DefaultRole,
    string RoleClaim,
    IReadOnlyList<string> AdminClaimValues,
    IReadOnlyList<string> DeveloperClaimValues,
    IReadOnlyList<string> BreakGlassEmails,
    bool Enabled,
    bool ClientSecretConfigured,
    string CallbackUrl,
    DateTimeOffset UpdatedAt);

public static class EnterpriseOidcEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/organizations/{organizationId:guid}/sso", GetConfiguration);
        app.MapPut("/api/organizations/{organizationId:guid}/sso", SaveConfiguration).RequireRateLimiting("auth");
        app.MapDelete("/api/organizations/{organizationId:guid}/sso", DisableConfiguration).RequireRateLimiting("auth");
        app.MapPost("/api/auth/oidc/start", Start).RequireRateLimiting("auth");
        app.MapGet("/api/auth/oidc/callback", Callback).RequireRateLimiting("auth");
    }

    public static async Task<bool> SessionCanAccessOrganization(AppDbContext db, UserSession session, Membership membership)
    {
        var provider = await db.EnterpriseOidcProviders.AsNoTracking()
            .SingleOrDefaultAsync(item => item.OrganizationId == membership.OrganizationId && item.Enabled);
        if (provider is null || !string.Equals(provider.AccessMode, "required", StringComparison.Ordinal)) return true;
        if (session.AuthenticationMethod == "oidc" && session.OidcProviderId == provider.Id) return true;
        if (membership.Role != MembershipRole.Owner || membership.User.MfaEnabledAt is null) return false;
        return ReadList(provider.BreakGlassEmailsJson).Contains(membership.User.NormalizedEmail, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<IResult> GetConfiguration(Guid organizationId, HttpContext context, AppDbContext db, IConfiguration configuration)
    {
        var actor = await Program.MembershipFor(context, db, organizationId);
        if (actor is null) return Program.NotFound();
        var provider = await db.EnterpriseOidcProviders.AsNoTracking().SingleOrDefaultAsync(item => item.OrganizationId == organizationId);
        return provider is null
            ? Results.Ok(new { configured = false, callbackUrl = CallbackUrl(configuration) })
            : Results.Ok(View(provider, CallbackUrl(configuration)));
    }

    private static async Task<IResult> SaveConfiguration(
        Guid organizationId,
        EnterpriseOidcConfigurationRequest request,
        HttpContext context,
        AppDbContext db,
        OidcSecurity security,
        OidcProtocol protocol,
        IConfiguration configuration)
    {
        var session = await Program.CurrentSession(context, db);
        if (session is null) return Program.Unauthorized();
        var actor = await db.Memberships.Include(item => item.User).Include(item => item.Organization)
            .SingleOrDefaultAsync(item => item.OrganizationId == organizationId && item.UserId == session.UserId && item.Organization.Status == RecordStatus.Active);
        if (actor is null) return Program.NotFound();
        if (actor.Role != MembershipRole.Owner) return Program.Forbidden();
        if (!await SessionCanAccessOrganization(db, session, actor)) return Program.NotFound();

        var displayName = request.DisplayName?.Trim();
        var issuer = request.Issuer?.Trim().TrimEnd('/');
        var clientId = request.ClientId?.Trim();
        var accessMode = request.AccessMode?.Trim().ToLowerInvariant();
        var tokenAuthMethod = request.TokenEndpointAuthMethod?.Trim().ToLowerInvariant() ?? "client_secret_basic";
        var roleClaim = request.RoleClaim?.Trim() ?? "groups";
        if (displayName is null || displayName.Length is < 2 or > 80 || issuer is null || clientId is null || clientId.Length is < 2 or > 300)
            return Program.Validation("Display name, issuer and client ID are required.");
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var issuerUri) || issuerUri.Fragment.Length > 0 || issuerUri.Query.Length > 0)
            return Program.Validation("Issuer must be an absolute URL without query or fragment.");
        if (accessMode is not ("optional" or "required")) return Program.Validation("Access mode must be optional or required.");
        if (tokenAuthMethod is not ("client_secret_basic" or "client_secret_post"))
            return Program.Validation("Token endpoint authentication must be client_secret_basic or client_secret_post.");
        if (roleClaim.Length is < 1 or > 100) return Program.Validation("Role claim must be between 1 and 100 characters.");
        if (!Enum.TryParse<MembershipRole>(request.DefaultRole, true, out var defaultRole) || defaultRole is MembershipRole.Owner or MembershipRole.Admin)
            return Program.Validation("Default SSO role must be viewer or developer. Owner and admin require explicit claim mapping or manual assignment.");

        var domains = NormalizeDomains(request.AllowedDomains);
        var adminValues = NormalizeValues(request.AdminClaimValues, 40, 100);
        var developerValues = NormalizeValues(request.DeveloperClaimValues, 40, 100);
        var breakGlass = NormalizeEmails(request.BreakGlassEmails);
        if (domains.Count == 0) return Program.Validation("At least one allowed email domain is required.");
        if (adminValues.Overlaps(developerValues)) return Program.Validation("A claim value cannot map to both admin and developer.");
        if (accessMode == "required")
        {
            if (actor.User.MfaEnabledAt is null)
                return Results.Conflict(new { title = "Enable account MFA before requiring SSO.", detail = "The break-glass owner must have an independent second factor." });
            if (!breakGlass.Contains(actor.User.NormalizedEmail))
                return Program.Validation("The owner enabling required SSO must remain in the break-glass email list.");
        }

        OidcDiscovery discovery;
        try { discovery = await protocol.Discover(issuer, true, context.RequestAborted); }
        catch (OidcProtocolException exception) { return Program.Validation(exception.Message); }

        var provider = await db.EnterpriseOidcProviders.SingleOrDefaultAsync(item => item.OrganizationId == organizationId);
        if (provider is null && string.IsNullOrWhiteSpace(request.ClientSecret))
            return Program.Validation("Client secret is required when creating an OIDC provider.");
        var now = DateTimeOffset.UtcNow;
        if (provider is null)
        {
            provider = new EnterpriseOidcProvider
            {
                OrganizationId = organizationId,
                DisplayName = displayName,
                Issuer = discovery.Issuer,
                ClientId = clientId,
                ClientSecretCiphertext = security.Encrypt(request.ClientSecret!, "client-secret"),
                AllowedDomainsJson = WriteList(domains),
                AccessMode = accessMode,
                AutoProvision = request.AutoProvision,
                DefaultRole = defaultRole,
                RoleClaim = roleClaim,
                AdminClaimValuesJson = WriteList(adminValues),
                DeveloperClaimValuesJson = WriteList(developerValues),
                BreakGlassEmailsJson = WriteList(breakGlass),
                TokenEndpointAuthMethod = tokenAuthMethod,
                CreatedByUserId = actor.UserId,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.EnterpriseOidcProviders.Add(provider);
        }
        else
        {
            provider.DisplayName = displayName;
            provider.Issuer = discovery.Issuer;
            provider.ClientId = clientId;
            if (!string.IsNullOrWhiteSpace(request.ClientSecret))
                provider.ClientSecretCiphertext = security.Encrypt(request.ClientSecret, "client-secret");
            provider.AllowedDomainsJson = WriteList(domains);
            provider.AccessMode = accessMode;
            provider.AutoProvision = request.AutoProvision;
            provider.DefaultRole = defaultRole;
            provider.RoleClaim = roleClaim;
            provider.AdminClaimValuesJson = WriteList(adminValues);
            provider.DeveloperClaimValuesJson = WriteList(developerValues);
            provider.BreakGlassEmailsJson = WriteList(breakGlass);
            provider.TokenEndpointAuthMethod = tokenAuthMethod;
            provider.Enabled = true;
            provider.UpdatedAt = now;
        }
        db.AuditEvents.Add(new AuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = actor.UserId,
            Action = "sso.oidc.configured",
            ResourceType = "oidc_provider",
            ResourceId = provider.Id,
            DiffJson = JsonSerializer.Serialize(new { provider.DisplayName, provider.Issuer, provider.ClientId, domains, accessMode, request.AutoProvision, defaultRole, roleClaim, adminValues, developerValues, breakGlass, tokenAuthMethod })
        });
        await db.SaveChangesAsync();
        return Results.Ok(View(provider, CallbackUrl(configuration)));
    }

    private static async Task<IResult> DisableConfiguration(Guid organizationId, HttpContext context, AppDbContext db)
    {
        var actor = await Program.MembershipFor(context, db, organizationId);
        if (actor is null) return Program.NotFound();
        if (actor.Role != MembershipRole.Owner) return Program.Forbidden();
        var provider = await db.EnterpriseOidcProviders.SingleOrDefaultAsync(item => item.OrganizationId == organizationId && item.Enabled);
        if (provider is null) return Program.NotFound();
        provider.Enabled = false;
        provider.AccessMode = "optional";
        provider.UpdatedAt = DateTimeOffset.UtcNow;
        await db.OidcLoginStates.Where(item => item.OidcProviderId == provider.Id && item.UsedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UsedAt, DateTimeOffset.UtcNow));
        db.AuditEvents.Add(new AuditEvent { OrganizationId = organizationId, ActorUserId = actor.UserId, Action = "sso.oidc.disabled", ResourceType = "oidc_provider", ResourceId = provider.Id, DiffJson = "{\"enabled\":false}" });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Start(
        OidcStartRequest request,
        HttpContext context,
        AppDbContext db,
        OidcSecurity security,
        OidcProtocol protocol,
        IConfiguration configuration)
    {
        var slug = request.OrganizationSlug?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(slug)) return Program.Validation("Organization key is required.");
        var provider = await db.EnterpriseOidcProviders.Include(item => item.Organization)
            .SingleOrDefaultAsync(item => item.Organization.Slug == slug && item.Organization.Status == RecordStatus.Active && item.Enabled);
        if (provider is null) return Results.Problem(statusCode: 404, title: "Enterprise sign-in is not available for that organization.");
        OidcDiscovery discovery;
        try { discovery = await protocol.Discover(provider.Issuer, false, context.RequestAborted); }
        catch (OidcProtocolException) { return Results.Problem(statusCode: 503, title: "Enterprise identity provider unavailable.", detail: "The organization administrator should verify its OIDC configuration."); }

        var state = Program.NewToken(32);
        var nonce = Program.NewToken(32);
        var verifier = Program.NewToken(48);
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var redirectUri = CallbackUrl(configuration);
        var loginState = new OidcLoginState
        {
            OidcProviderId = provider.Id,
            StateHash = Program.Hash(state),
            NonceHash = Program.Hash(nonce),
            CodeVerifierCiphertext = security.Encrypt(verifier, "pkce-verifier"),
            RedirectUri = redirectUri,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5)
        };
        db.OidcLoginStates.Add(loginState);
        await db.OidcLoginStates.Where(item => item.ExpiresAt < DateTimeOffset.UtcNow.AddHours(-1)).ExecuteDeleteAsync();
        await db.SaveChangesAsync();
        var parameters = new Dictionary<string, string?>
        {
            ["client_id"] = provider.ClientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256"
        };
        return Results.Ok(new { authorizationUrl = QueryHelpers.AddQueryString(discovery.AuthorizationEndpoint, parameters), providerName = provider.DisplayName, loginState.ExpiresAt });
    }

    private static async Task<IResult> Callback(
        HttpContext context,
        AppDbContext db,
        OidcSecurity security,
        OidcProtocol protocol,
        IPasswordHasher<User> passwordHasher,
        IConfiguration configuration,
        ILoggerFactory loggerFactory)
    {
        var webOrigin = WebOrigin(configuration);
        var stateValue = context.Request.Query["state"].ToString();
        var code = context.Request.Query["code"].ToString();
        if (!string.IsNullOrWhiteSpace(context.Request.Query["error"]) || string.IsNullOrWhiteSpace(stateValue) || string.IsNullOrWhiteSpace(code))
            return Results.Redirect($"{webOrigin}/login?sso=failed");
        var loginState = await db.OidcLoginStates.Include(item => item.OidcProvider).ThenInclude(item => item.Organization)
            .SingleOrDefaultAsync(item => item.StateHash == Program.Hash(stateValue));
        if (loginState is null || loginState.ExpiresAt <= DateTimeOffset.UtcNow || loginState.UsedAt is not null || !loginState.OidcProvider.Enabled)
            return Results.Redirect($"{webOrigin}/login?sso=expired");
        var consumed = await db.OidcLoginStates.Where(item => item.Id == loginState.Id && item.UsedAt == null && item.ExpiresAt > DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UsedAt, DateTimeOffset.UtcNow));
        if (consumed != 1) return Results.Redirect($"{webOrigin}/login?sso=expired");

        try
        {
            var provider = loginState.OidcProvider;
            var verifier = security.Decrypt(loginState.CodeVerifierCiphertext, "pkce-verifier");
            var clientSecret = security.Decrypt(provider.ClientSecretCiphertext, "client-secret");
            var identity = await protocol.ExchangeAndValidate(provider, code, verifier, loginState.RedirectUri, clientSecret, context.RequestAborted);
            if (!FixedHashEquals(loginState.NonceHash, Program.Hash(identity.Nonce))) throw new OidcProtocolException("Nonce validation failed.");
            if (!identity.EmailVerified) throw new OidcProtocolException("The provider did not verify the email address.");
            var normalizedEmail = Program.NormalizeEmail(identity.Email) ?? throw new OidcProtocolException("The provider returned an invalid email address.");
            var domain = normalizedEmail[(normalizedEmail.LastIndexOf('@') + 1)..].ToLowerInvariant();
            if (!ReadList(provider.AllowedDomainsJson).Contains(domain, StringComparer.OrdinalIgnoreCase))
                throw new OidcProtocolException("The account domain is not allowed for this organization.");

            var linked = await db.OidcIdentities.Include(item => item.User)
                .SingleOrDefaultAsync(item => item.OidcProviderId == provider.Id && item.Subject == identity.Subject);
            User user;
            var now = DateTimeOffset.UtcNow;
            if (linked is not null)
            {
                user = linked.User;
                if (!string.Equals(user.NormalizedEmail, normalizedEmail, StringComparison.Ordinal))
                    throw new OidcProtocolException("The linked identity email changed and requires administrator review.");
                linked.LastLoginAt = now;
            }
            else
            {
                user = await db.Users.SingleOrDefaultAsync(item => item.NormalizedEmail == normalizedEmail) ?? new User
                {
                    Email = identity.Email.Trim(),
                    NormalizedEmail = normalizedEmail,
                    DisplayName = CleanDisplayName(identity.DisplayName, identity.Email),
                    PasswordHash = "pending",
                    PasswordLoginDisabled = true,
                    EmailVerifiedAt = now
                };
                if (user.Id == Guid.Empty) user.Id = Guid.NewGuid();
                if (user.PasswordHash == "pending") user.PasswordHash = passwordHasher.HashPassword(user, Program.NewToken(48));
                if (db.Entry(user).State == EntityState.Detached)
                {
                    if (!provider.AutoProvision) throw new OidcProtocolException("Automatic account provisioning is disabled.");
                    db.Users.Add(user);
                }
                else if (user.EmailVerifiedAt is null)
                    throw new OidcProtocolException("The existing Switchyard account must verify its email before linking SSO.");
                linked = new OidcIdentity { OidcProviderId = provider.Id, Subject = identity.Subject, User = user, Email = identity.Email.Trim(), CreatedAt = now, LastLoginAt = now };
                db.OidcIdentities.Add(linked);
            }

            var membership = await db.Memberships.SingleOrDefaultAsync(item => item.OrganizationId == provider.OrganizationId && item.UserId == user.Id);
            var mappedRole = MapRole(provider, identity.Claims);
            if (membership is null)
            {
                if (!provider.AutoProvision) throw new OidcProtocolException("This account is not assigned to the organization.");
                membership = new Membership { OrganizationId = provider.OrganizationId, User = user, Role = mappedRole };
                db.Memberships.Add(membership);
            }
            else if (membership.Role != MembershipRole.Owner)
                membership.Role = mappedRole;
            user.LastLoginAt = now;
            db.AuditEvents.Add(new AuditEvent
            {
                OrganizationId = provider.OrganizationId,
                ActorUserId = user.Id,
                Action = "sso.oidc.login",
                ResourceType = "oidc_identity",
                ResourceId = linked.Id,
                DiffJson = JsonSerializer.Serialize(new { provider = provider.DisplayName, role = membership.Role.ToString().ToLowerInvariant(), provisioned = linked.CreatedAt == now })
            });
            await db.SaveChangesAsync();
            await Program.IssueSession(context, db, user.Id, "oidc", provider.Id);
            return Results.Redirect($"{webOrigin}/organizations/{provider.OrganizationId}/overview?sso=success");
        }
        catch (Exception exception) when (exception is OidcProtocolException or CryptographicException or SecurityTokenException or JsonException or HttpRequestException)
        {
            loggerFactory.CreateLogger("Switchyard.OIDC").LogWarning(exception, "Enterprise OIDC callback failed for login state {LoginStateId}", loginState.Id);
            return Results.Redirect($"{webOrigin}/login?sso=failed");
        }
    }

    private static MembershipRole MapRole(EnterpriseOidcProvider provider, IReadOnlyList<Claim> claims)
    {
        var values = claims.Where(claim => claim.Type == provider.RoleClaim).Select(claim => claim.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (values.Overlaps(ReadList(provider.AdminClaimValuesJson))) return MembershipRole.Admin;
        if (values.Overlaps(ReadList(provider.DeveloperClaimValuesJson))) return MembershipRole.Developer;
        return provider.DefaultRole;
    }

    private static OidcProviderView View(EnterpriseOidcProvider provider, string callbackUrl) => new(
        true,
        provider.Id,
        provider.DisplayName,
        provider.Issuer,
        provider.ClientId,
        provider.TokenEndpointAuthMethod,
        ReadList(provider.AllowedDomainsJson),
        provider.AccessMode,
        provider.AutoProvision,
        provider.DefaultRole.ToString().ToLowerInvariant(),
        provider.RoleClaim,
        ReadList(provider.AdminClaimValuesJson),
        ReadList(provider.DeveloperClaimValuesJson),
        ReadList(provider.BreakGlassEmailsJson).Select(item => item.ToLowerInvariant()).ToArray(),
        provider.Enabled,
        !string.IsNullOrWhiteSpace(provider.ClientSecretCiphertext),
        callbackUrl,
        provider.UpdatedAt);

    private static HashSet<string> NormalizeDomains(IReadOnlyList<string>? values) => NormalizeValues(values, 20, 253)
        .Where(value => value.Length is > 0 and <= 253 && value.All(character => char.IsLetterOrDigit(character) || character is '.' or '-'))
        .Select(value => value.Trim('.').ToLowerInvariant()).Where(value => value.Contains('.')).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> NormalizeEmails(IReadOnlyList<string>? values) => (values ?? [])
        .Select(Program.NormalizeEmail).Where(value => value is not null).Cast<string>().Take(20).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> NormalizeValues(IReadOnlyList<string>? values, int maximumCount, int maximumLength) => (values ?? [])
        .Select(value => value?.Trim()).Where(value => !string.IsNullOrWhiteSpace(value) && value!.Length <= maximumLength)
        .Cast<string>().Take(maximumCount).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static string[] ReadList(string json) => JsonSerializer.Deserialize<string[]>(json, JsonOptions) ?? [];
    private static string WriteList(IEnumerable<string> values) => JsonSerializer.Serialize(values.Order(StringComparer.OrdinalIgnoreCase), JsonOptions);
    private static string CallbackUrl(IConfiguration configuration) => configuration["OIDC_CALLBACK_URL"] ?? $"{WebOrigin(configuration)}/api/auth/oidc/callback";
    private static string WebOrigin(IConfiguration configuration) => (configuration["WEB_ORIGINS"] ?? configuration["WEB_ORIGIN"] ?? "http://localhost:3000")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0].TrimEnd('/');
    private static bool FixedHashEquals(string expected, string provided) => expected.Length == provided.Length
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(provided));
    private static string CleanDisplayName(string? name, string email)
    {
        var candidate = string.IsNullOrWhiteSpace(name) ? email.Split('@')[0] : name.Trim();
        candidate = new string(candidate.Where(character => !char.IsControl(character)).ToArray());
        return candidate[..Math.Min(candidate.Length, 120)];
    }
}

public sealed class OidcSecurity(IConfiguration configuration, IHostEnvironment environment)
{
    private readonly byte[] _key = ResolveKey(configuration, environment);

    public string Encrypt(string plaintext, string purpose)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[Encoding.UTF8.GetByteCount(plaintext)];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, Encoding.UTF8.GetBytes(plaintext), ciphertext, tag, Encoding.UTF8.GetBytes($"switchyard:oidc:{purpose}:v1"));
        return $"v1.{WebEncoders.Base64UrlEncode(nonce)}.{WebEncoders.Base64UrlEncode(ciphertext)}.{WebEncoders.Base64UrlEncode(tag)}";
    }

    public string Decrypt(string value, string purpose)
    {
        var parts = value.Split('.');
        if (parts.Length != 4 || parts[0] != "v1") throw new CryptographicException("Unsupported OIDC secret format.");
        var nonce = WebEncoders.Base64UrlDecode(parts[1]);
        var ciphertext = WebEncoders.Base64UrlDecode(parts[2]);
        var tag = WebEncoders.Base64UrlDecode(parts[3]);
        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, Encoding.UTF8.GetBytes($"switchyard:oidc:{purpose}:v1"));
        return Encoding.UTF8.GetString(plaintext);
    }

    private static byte[] ResolveKey(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration["OIDC_ENCRYPTION_KEY"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            try
            {
                var decoded = Convert.FromBase64String(configured);
                if (decoded.Length == 32) return decoded;
            }
            catch (FormatException) { }
            throw new InvalidOperationException("OIDC_ENCRYPTION_KEY must be a base64-encoded 32-byte key.");
        }
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("OIDC_ENCRYPTION_KEY is required outside development.");
        return SHA256.HashData(Encoding.UTF8.GetBytes(configuration["API_KEY_HASH_KEY"] ?? "switchyard-local-oidc-key"));
    }
}

public sealed record OidcDiscovery(string Issuer, string AuthorizationEndpoint, string TokenEndpoint, string JwksUri, IReadOnlyList<SecurityKey> SigningKeys, DateTimeOffset ExpiresAt);
public sealed record ValidatedOidcIdentity(string Subject, string Email, bool EmailVerified, string? DisplayName, string Nonce, IReadOnlyList<Claim> Claims);
public sealed class OidcProtocolException(string message) : Exception(message);

public sealed class OidcProtocol(IHttpClientFactory httpClients, IHostEnvironment environment)
{
    private static readonly JsonWebTokenHandler TokenHandler = new() { MapInboundClaims = false };
    private readonly ConcurrentDictionary<string, OidcDiscovery> _cache = new(StringComparer.Ordinal);

    public async Task<OidcDiscovery> Discover(string issuer, bool forceRefresh, CancellationToken cancellationToken)
    {
        issuer = issuer.TrimEnd('/');
        if (!forceRefresh && _cache.TryGetValue(issuer, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow) return cached;
        EnsureEndpoint(issuer, "issuer");
        var client = httpClients.CreateClient("oidc");
        var configurationUrl = $"{issuer}/.well-known/openid-configuration";
        using var response = await client.GetAsync(configurationUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new OidcProtocolException("OIDC discovery endpoint could not be loaded.");
        var payload = await ReadBounded(response, cancellationToken);
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        var discoveredIssuer = RequiredString(root, "issuer").TrimEnd('/');
        if (!string.Equals(issuer, discoveredIssuer, StringComparison.Ordinal)) throw new OidcProtocolException("OIDC discovery issuer does not match the configured issuer.");
        var authorizationEndpoint = RequiredString(root, "authorization_endpoint");
        var tokenEndpoint = RequiredString(root, "token_endpoint");
        var jwksUri = RequiredString(root, "jwks_uri");
        EnsureEndpoint(authorizationEndpoint, "authorization endpoint");
        EnsureEndpoint(tokenEndpoint, "token endpoint");
        EnsureEndpoint(jwksUri, "JWKS endpoint");
        if (root.TryGetProperty("code_challenge_methods_supported", out var methods)
            && !methods.EnumerateArray().Any(item => item.GetString() == "S256"))
            throw new OidcProtocolException("The provider does not advertise PKCE S256 support.");
        using var keysResponse = await client.GetAsync(jwksUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!keysResponse.IsSuccessStatusCode) throw new OidcProtocolException("OIDC signing keys could not be loaded.");
        var keySet = new JsonWebKeySet(await ReadBounded(keysResponse, cancellationToken));
        var keys = keySet.GetSigningKeys();
        if (keys.Count == 0) throw new OidcProtocolException("OIDC provider returned no usable signing keys.");
        var discovery = new OidcDiscovery(discoveredIssuer, authorizationEndpoint, tokenEndpoint, jwksUri, keys.ToArray(), DateTimeOffset.UtcNow.AddMinutes(15));
        _cache[issuer] = discovery;
        return discovery;
    }

    public async Task<ValidatedOidcIdentity> ExchangeAndValidate(
        EnterpriseOidcProvider provider,
        string code,
        string verifier,
        string redirectUri,
        string clientSecret,
        CancellationToken cancellationToken)
    {
        var discovery = await Discover(provider.Issuer, false, cancellationToken);
        var idToken = await Exchange(discovery.TokenEndpoint, provider, code, verifier, redirectUri, clientSecret, cancellationToken);
        var validation = await Validate(idToken, provider, discovery);
        if (!validation.IsValid && validation.Exception is SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException)
        {
            discovery = await Discover(provider.Issuer, true, cancellationToken);
            validation = await Validate(idToken, provider, discovery);
        }
        if (!validation.IsValid) throw new OidcProtocolException("OIDC ID token validation failed.");
        var claims = validation.ClaimsIdentity.Claims.ToArray();
        var subject = ClaimValue(claims, "sub");
        var email = ClaimValue(claims, "email");
        var nonce = ClaimValue(claims, "nonce");
        var verified = string.Equals(ClaimValue(claims, "email_verified"), "true", StringComparison.OrdinalIgnoreCase);
        var name = claims.FirstOrDefault(claim => claim.Type == "name")?.Value;
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(nonce))
            throw new OidcProtocolException("OIDC ID token is missing subject, email or nonce.");
        return new ValidatedOidcIdentity(subject, email, verified, name, nonce, claims);
    }

    private async Task<string> Exchange(string endpoint, EnterpriseOidcProvider provider, string code, string verifier, string redirectUri, string clientSecret, CancellationToken cancellationToken)
    {
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = provider.ClientId,
            ["code_verifier"] = verifier
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (provider.TokenEndpointAuthMethod == "client_secret_post") fields["client_secret"] = clientSecret;
        else
        {
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(provider.ClientId)}:{Uri.EscapeDataString(clientSecret)}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        }
        request.Content = new FormUrlEncodedContent(fields);
        using var response = await httpClients.CreateClient("oidc").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new OidcProtocolException("OIDC authorization code exchange failed.");
        using var document = JsonDocument.Parse(await ReadBounded(response, cancellationToken));
        return RequiredString(document.RootElement, "id_token");
    }

    private static Task<TokenValidationResult> Validate(string token, EnterpriseOidcProvider provider, OidcDiscovery discovery) => TokenHandler.ValidateTokenAsync(token, new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = discovery.Issuer,
        ValidateAudience = true,
        ValidAudience = provider.ClientId,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKeys = discovery.SigningKeys,
        ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256],
        ClockSkew = TimeSpan.FromMinutes(2)
    });

    private void EnsureEndpoint(string value, string label)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Fragment.Length > 0)
            throw new OidcProtocolException($"OIDC {label} must be an absolute URL.");
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing") && uri.Scheme != Uri.UriSchemeHttps)
            throw new OidcProtocolException($"OIDC {label} must use HTTPS.");
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) throw new OidcProtocolException($"OIDC {label} uses an unsupported scheme.");
        }
    }

    private static string RequiredString(JsonElement root, string property) => root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
        ? value.GetString()! : throw new OidcProtocolException($"OIDC response is missing {property}.");
    private static string ClaimValue(IEnumerable<Claim> claims, string type) => claims.FirstOrDefault(claim => claim.Type == type)?.Value ?? "";
    private static async Task<string> ReadBounded(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > 1_048_576) throw new OidcProtocolException("OIDC response exceeded the size limit.");
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (bytes.Length > 1_048_576) throw new OidcProtocolException("OIDC response exceeded the size limit.");
        return Encoding.UTF8.GetString(bytes);
    }
}

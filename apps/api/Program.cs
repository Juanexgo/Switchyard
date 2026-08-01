using System.Security.Cryptography;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Microsoft.Extensions.Logging;

namespace Switchyard.Api;

public partial class Program
{
    private const string SessionCookie = "switchyard.session";
    private const string CsrfCookie = "switchyard.csrf";
    private const int MaximumFailedLogins = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private static readonly User DummyUser = new() { Email = "dummy@invalid.test", NormalizedEmail = "DUMMY@INVALID.TEST", DisplayName = "Dummy", PasswordHash = "pending" };
    private static readonly string DummyPasswordHash = new PasswordHasher<User>().HashPassword(DummyUser, "not-a-real-password-7C4hK3pL");

    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
            ValidateProductionConfiguration(builder.Configuration);
        var connectionString = builder.Configuration["DATABASE_URL"]
            ?? builder.Configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Database connection is required.");
        var authPermitLimit = Math.Clamp(
            builder.Configuration.GetValue("AUTH_RATE_LIMIT_PER_MINUTE", 12),
            5,
            500);

        builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = 1_048_576);
        builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        builder.Services.AddSingleton<MfaSecurity>();
        builder.Services.AddSingleton<OidcSecurity>();
        builder.Services.AddSingleton<OidcProtocol>();
        builder.Services.AddSingleton<FileEmailSender>();
        builder.Services.AddSingleton<ResendEmailSender>();
        builder.Services.AddSingleton<ILocalEmailSender>(services =>
            string.Equals(builder.Configuration["EMAIL_PROVIDER"], "resend", StringComparison.OrdinalIgnoreCase)
                ? services.GetRequiredService<ResendEmailSender>()
                : services.GetRequiredService<FileEmailSender>());
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ISdkKeyAuthenticationCache, SdkKeyAuthenticationCache>();
        builder.Services.AddSingleton<IFlagConfigurationSource, EfFlagConfigurationSource>();
        builder.Services.AddSingleton<IFlagConfigurationCache, FlagConfigurationCache>();
        builder.Services.AddSingleton<IConfigurationChangeHub, ConfigurationChangeHub>();
        builder.Services.AddHttpClient("security-assessment", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(8);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Switchyard-Security-Assessment/0.1");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddHttpClient("stripe", client =>
        {
            client.BaseAddress = new Uri("https://api.stripe.com/v1/");
            client.Timeout = TimeSpan.FromSeconds(12);
        });
        builder.Services.AddHttpClient("ai-provider", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(
                builder.Configuration.GetValue("AI_TIMEOUT_SECONDS", 120),
                10,
                300));
        });
        builder.Services.AddHttpClient("email", client =>
        {
            client.BaseAddress = new Uri("https://api.resend.com/");
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        builder.Services.AddHttpClient("oidc", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(12);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Switchyard-OIDC/1.0");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddHttpClient<IGitHubAppClient, GitHubAppClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
        });
        builder.Services.AddHostedService<RedisConfigurationSubscriber>();
        builder.Services.AddSingleton<EvaluationTelemetry>();
        builder.Services.AddSingleton<IEvaluationTelemetry>(services => services.GetRequiredService<EvaluationTelemetry>());
        builder.Services.AddHostedService(services => services.GetRequiredService<EvaluationTelemetry>());
        builder.Services.AddHostedService<AnalyticsRetentionService>();
        var otlpEnabled = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        builder.Services.Configure<LoggerFactoryOptions>(options => options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId | ActivityTrackingOptions.ParentId);
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("switchyard-api"))
            .WithTracing(tracing =>
            {
                tracing.AddSource(SwitchyardTelemetry.SourceName).AddSource("Npgsql").AddAspNetCoreInstrumentation(options => options.Filter = context => context.Request.Path != "/health" && context.Request.Path != "/internal/metrics");
                if (otlpEnabled) tracing.AddOtlpExporter();
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter(SwitchyardTelemetry.SourceName).AddAspNetCoreInstrumentation().AddRuntimeInstrumentation().AddPrometheusExporter();
                if (otlpEnabled) metrics.AddOtlpExporter();
            });
        builder.Services.AddProblemDetails();
        builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
            .WithOrigins((builder.Configuration["WEB_ORIGINS"] ?? builder.Configuration["WEB_ORIGIN"] ?? "http://localhost:3000").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .WithHeaders("Content-Type", "Authorization", "X-CSRF-Token", "X-Switchyard-Key", "traceparent", "tracestate", "baggage")
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS").AllowCredentials()));
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (rejection, cancellationToken) =>
            {
                rejection.HttpContext.Response.Headers.RetryAfter = "60";
                await rejection.HttpContext.Response.WriteAsJsonAsync(new { title = "Too many requests.", detail = "Wait before trying again." }, cancellationToken);
            };
            options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("evaluation", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Request.Headers["X-Switchyard-Key"].ToString() is { Length: > 0 } key ? key[..Math.Min(32, key.Length)] : context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 1_000, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("security-assessment", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 6, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
            options.AddPolicy("ai-assistant", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
            options.AddPolicy("github-integration", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
            options.AddPolicy("github-webhook", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });

        var app = builder.Build();
        app.UseExceptionHandler();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.XFrameOptions = "DENY";
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            if (context.Request.Path.StartsWithSegments("/api/auth"))
                context.Response.Headers.CacheControl = "no-store";
            var environment = context.RequestServices.GetRequiredService<IHostEnvironment>();
            if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
                context.Response.Headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
            await next();
        });
        app.Use(async (context, next) =>
        {
            var environment = context.RequestServices.GetRequiredService<IHostEnvironment>();
            if (context.Request.Path == "/internal/metrics" && !environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            {
                var expected = context.RequestServices.GetRequiredService<IConfiguration>()["METRICS_BEARER_TOKEN"] ?? "";
                var authorization = context.Request.Headers.Authorization.ToString();
                var provided = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization[7..].Trim() : "";
                if (expected.Length != provided.Length
                    || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided)))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
            }
            await next();
        });
        app.UseCors();
        app.UseRateLimiter();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api")
                && !context.Request.Path.StartsWithSegments("/api/sdk")
                && !context.Request.Path.StartsWithSegments("/api/billing/webhooks")
                && !context.Request.Path.StartsWithSegments("/api/integrations/github/webhooks")
                && !HttpMethods.IsGet(context.Request.Method)
                && !HttpMethods.IsHead(context.Request.Method)
                && !HttpMethods.IsOptions(context.Request.Method))
            {
                var cookie = context.Request.Cookies[CsrfCookie];
                var header = context.Request.Headers["X-CSRF-Token"].ToString();
                if (string.IsNullOrWhiteSpace(cookie) || string.IsNullOrWhiteSpace(header)
                    || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(header)))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { title = "Invalid security token." });
                    return;
                }
            }
            await next();
        });

        MapEndpoints(app);
        app.MapPrometheusScrapingEndpoint("/internal/metrics");

        if (builder.Configuration.GetValue<bool>("MigrateOnStart")
            || string.Equals(builder.Configuration["MIGRATE_ON_START"], "true", StringComparison.OrdinalIgnoreCase))
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();
            if (string.Equals(builder.Configuration["SEED_DEMO_DATA"], "true", StringComparison.OrdinalIgnoreCase))
                await SeedDemoData(db, scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>(), builder.Configuration);
        }

        await app.RunAsync();
    }

    public static void ValidateProductionConfiguration(IConfiguration configuration)
    {
        var key = configuration["API_KEY_HASH_KEY"];
        if (string.IsNullOrWhiteSpace(key) || key.Length < 32
            || key.Contains("local", StringComparison.OrdinalIgnoreCase)
            || key.Contains("replace", StringComparison.OrdinalIgnoreCase)
            || key.Contains("change-me", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("API_KEY_HASH_KEY must be a non-default secret of at least 32 characters.");

        if (string.Equals(configuration["SEED_DEMO_DATA"], "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("SEED_DEMO_DATA must be disabled outside development.");

        var origins = (configuration["WEB_ORIGINS"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (origins.Length == 0 || origins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("WEB_ORIGINS must contain explicit HTTPS origins outside development.");

        var database = configuration["DATABASE_URL"] ?? "";
        if (database.Contains("local-development-only", StringComparison.OrdinalIgnoreCase)
            || (!database.Contains("SSL Mode=Require", StringComparison.OrdinalIgnoreCase)
                && !database.Contains("SSL Mode=VerifyFull", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("DATABASE_URL must use non-demo credentials and require TLS outside development.");
        var redis = configuration["REDIS_URL"] ?? "";
        if (!redis.Contains("ssl=true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("REDIS_URL must require TLS outside development.");
        if (string.Equals(configuration["MIGRATE_ON_START"], "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("MIGRATE_ON_START must be disabled outside development.");
        if (!string.IsNullOrWhiteSpace(configuration["EMAIL_VERIFICATION_FIXED_CODE"]))
            throw new InvalidOperationException("EMAIL_VERIFICATION_FIXED_CODE is test-only and must be disabled outside development.");
        if (!string.Equals(configuration["EMAIL_PROVIDER"], "resend", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(configuration["RESEND_API_KEY"])
            || string.IsNullOrWhiteSpace(configuration["EMAIL_FROM"]))
            throw new InvalidOperationException("Production email verification requires EMAIL_PROVIDER=resend, RESEND_API_KEY and EMAIL_FROM.");
        var stripeSecret = configuration["STRIPE_SECRET_KEY"];
        var stripeWebhook = configuration["STRIPE_WEBHOOK_SECRET"];
        var stripePrices = new[] { configuration["STRIPE_PRO_PRICE_ID"], configuration["STRIPE_BUSINESS_PRICE_ID"], configuration["STRIPE_TEAM_PRICE_ID"] };
        if ((!string.IsNullOrWhiteSpace(stripeSecret) || !string.IsNullOrWhiteSpace(stripeWebhook) || stripePrices.Any(value => !string.IsNullOrWhiteSpace(value)))
            && (string.IsNullOrWhiteSpace(stripeSecret) || string.IsNullOrWhiteSpace(stripeWebhook) || stripePrices.All(string.IsNullOrWhiteSpace)))
            throw new InvalidOperationException("Stripe billing requires a secret key, webhook secret and at least one Pro or Business price ID.");
        var metricsToken = configuration["METRICS_BEARER_TOKEN"];
        if (string.IsNullOrWhiteSpace(metricsToken) || metricsToken.Length < 32)
            throw new InvalidOperationException("METRICS_BEARER_TOKEN must be a secret of at least 32 characters.");
        var otlp = configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        if (!string.IsNullOrWhiteSpace(otlp) && (!Uri.TryCreate(otlp, UriKind.Absolute, out var otlpUri) || otlpUri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("OTEL_EXPORTER_OTLP_ENDPOINT must use HTTPS outside development.");
        var githubSettings = new[]
        {
            configuration["GITHUB_APP_ID"],
            configuration["GITHUB_APP_SLUG"],
            configuration["GITHUB_CLIENT_ID"],
            configuration["GITHUB_CLIENT_SECRET"],
            configuration["GITHUB_PRIVATE_KEY_BASE64"],
            configuration["GITHUB_WEBHOOK_SECRET"],
            configuration["GITHUB_CALLBACK_URL"]
        };
        if (githubSettings.Any(value => !string.IsNullOrWhiteSpace(value))
            && githubSettings.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("GitHub App integration requires app ID/slug, client credentials, private key, webhook secret and callback URL.");
        if (!string.IsNullOrWhiteSpace(configuration["GITHUB_CALLBACK_URL"])
            && (!Uri.TryCreate(configuration["GITHUB_CALLBACK_URL"], UriKind.Absolute, out var githubCallback)
                || githubCallback.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("GITHUB_CALLBACK_URL must use HTTPS outside development.");
        var mfaEncryptionKey = configuration["MFA_ENCRYPTION_KEY"];
        try
        {
            if (string.IsNullOrWhiteSpace(mfaEncryptionKey) || Convert.FromBase64String(mfaEncryptionKey).Length != 32)
                throw new InvalidOperationException("MFA_ENCRYPTION_KEY must be a base64-encoded 32-byte key outside development.");
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("MFA_ENCRYPTION_KEY must be a base64-encoded 32-byte key outside development.");
        }
        var oidcEncryptionKey = configuration["OIDC_ENCRYPTION_KEY"];
        try
        {
            if (string.IsNullOrWhiteSpace(oidcEncryptionKey) || Convert.FromBase64String(oidcEncryptionKey).Length != 32)
                throw new InvalidOperationException("OIDC_ENCRYPTION_KEY must be a base64-encoded 32-byte key outside development.");
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("OIDC_ENCRYPTION_KEY must be a base64-encoded 32-byte key outside development.");
        }
        if (!string.IsNullOrWhiteSpace(configuration["OIDC_CALLBACK_URL"])
            && (!Uri.TryCreate(configuration["OIDC_CALLBACK_URL"], UriKind.Absolute, out var oidcCallback)
                || oidcCallback.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("OIDC_CALLBACK_URL must use HTTPS outside development.");
    }

    private static void MapEndpoints(WebApplication app)
    {
        app.MapGet("/health", async (AppDbContext db) =>
            await db.Database.CanConnectAsync() ? Results.Ok(new { status = "healthy" }) : Results.StatusCode(503));
        app.MapGet("/api/auth/csrf", (HttpContext context) =>
        {
            var token = NewToken(24);
            context.Response.Cookies.Append(CsrfCookie, token, CookieOptions(context, httpOnly: false, TimeSpan.FromHours(8)));
            return Results.NoContent();
        });

        app.MapPost("/api/auth/register", Register).RequireRateLimiting("auth");
        app.MapPost("/api/auth/email/verify", VerifyEmail).RequireRateLimiting("auth");
        app.MapPost("/api/auth/email/resend", ResendEmailVerification).RequireRateLimiting("auth");
        app.MapPost("/api/auth/login", Login).RequireRateLimiting("auth");
        app.MapPost("/api/auth/logout", Logout);
        app.MapGet("/api/auth/me", Me);
        app.MapPatch("/api/auth/me", UpdateProfile).RequireRateLimiting("auth");
        app.MapGet("/api/auth/sessions", ListSessions);
        app.MapDelete("/api/auth/sessions/{sessionId:guid}", RevokeSession);
        app.MapPost("/api/auth/sessions/revoke-others", RevokeOtherSessions);
        app.MapPost("/api/auth/password/change", ChangePassword).RequireRateLimiting("auth");
        app.MapPost("/api/auth/password/forgot", ForgotPassword).RequireRateLimiting("auth");
        app.MapPost("/api/auth/password/reset", ResetPassword).RequireRateLimiting("auth");
        MfaEndpoints.Map(app);
        EnterpriseOidcEndpoints.Map(app);

        app.MapGet("/api/organizations", ListOrganizations);
        app.MapPost("/api/organizations", CreateOrganization);
        app.MapGet("/api/organizations/{organizationId:guid}", GetOrganization);
        app.MapGet("/api/organizations/{organizationId:guid}/members", ListMembers);
        app.MapGet("/api/organizations/{organizationId:guid}/invitations", ListInvitations);
        app.MapPost("/api/organizations/{organizationId:guid}/invitations", InviteMember);
        app.MapPost("/api/organizations/{organizationId:guid}/invitations/{invitationId:guid}/resend", ResendInvitation);
        app.MapDelete("/api/organizations/{organizationId:guid}/invitations/{invitationId:guid}", RevokeInvitation);
        app.MapPost("/api/invitations/accept", AcceptInvitation);
        app.MapPatch("/api/organizations/{organizationId:guid}/members/{memberId:guid}", ChangeMemberRole);
        app.MapDelete("/api/organizations/{organizationId:guid}/members/{memberId:guid}", RemoveMember);
        FeatureManagementEndpoints.Map(app);
        EvaluationEndpoints.Map(app);
        RolloutEndpoints.Map(app);
        ObservabilityEndpoints.Map(app);
        SecurityAssessmentEndpoints.Map(app);
        BillingEndpoints.Map(app);
        AiTargetingEndpoints.Map(app);
        GitHubIntegrationEndpoints.Map(app);
    }

    private static async Task<IResult> Register(RegisterRequest request, AppDbContext db, IPasswordHasher<User> hasher, ILocalEmailSender emailSender, IConfiguration configuration, IHostEnvironment environment)
    {
        var email = NormalizeEmail(request.Email);
        if (email is null || string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > 120)
            return Validation("Provide a valid email and display name.");
        var passwordError = PasswordError(request.Password, request.Email);
        if (passwordError is not null) return Validation(passwordError);
        if (await db.Users.AnyAsync(x => x.NormalizedEmail == email))
            return Results.Conflict(new { title = "An account already exists for this email." });

        var user = new User { Email = request.Email!.Trim(), NormalizedEmail = email, DisplayName = request.DisplayName.Trim(), PasswordHash = "pending" };
        user.PasswordHash = hasher.HashPassword(user, request.Password!);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var verification = await IssueVerificationCode(user, db, emailSender, configuration, environment);
        return Results.Accepted(value: VerificationDelivery(
            user.Email,
            verification,
            "A verification code was sent."));
    }

    private static async Task<IResult> VerifyEmail(VerifyEmailRequest request, HttpContext context, AppDbContext db, IConfiguration configuration)
    {
        var normalized = NormalizeEmail(request.Email);
        if (normalized is null || request.Code is null || !Regex.IsMatch(request.Code, "^\\d{6}$"))
            return Validation("Enter the six-digit verification code.");
        var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == normalized);
        if (user is null || user.EmailVerifiedAt is not null)
            return Validation("The verification code is invalid or expired.");
        var challenge = await db.EmailVerificationChallenges
            .Where(x => x.UserId == user.Id && x.UsedAt == null && x.ExpiresAt > DateTimeOffset.UtcNow)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync();
        if (challenge is null || challenge.FailedAttempts >= 5)
            return Validation("The verification code is invalid or expired.");
        var expected = Convert.FromHexString(challenge.CodeHash);
        var provided = Convert.FromHexString(HashVerificationCode(user.NormalizedEmail, request.Code, configuration));
        if (!CryptographicOperations.FixedTimeEquals(expected, provided))
        {
            challenge.FailedAttempts++;
            if (challenge.FailedAttempts >= 5) challenge.UsedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            return Validation("The verification code is invalid or expired.");
        }
        var now = DateTimeOffset.UtcNow;
        challenge.UsedAt = now;
        user.EmailVerifiedAt = now;
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        await db.SaveChangesAsync();
        await IssueSession(context, db, user.Id);
        return Results.Ok(new { user.Id, user.Email, user.DisplayName, emailVerified = true });
    }

    private static async Task<IResult> ResendEmailVerification(ResendVerificationRequest request, AppDbContext db, ILocalEmailSender emailSender, IConfiguration configuration, IHostEnvironment environment)
    {
        var normalized = NormalizeEmail(request.Email);
        var user = normalized is null ? null : await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == normalized);
        VerificationIssue? verification = null;
        if (user is not null && user.EmailVerifiedAt is null)
        {
            var latest = await db.EmailVerificationChallenges.Where(x => x.UserId == user.Id)
                .OrderByDescending(x => x.LastSentAt).FirstOrDefaultAsync();
            if (latest is not null && latest.LastSentAt > DateTimeOffset.UtcNow.AddSeconds(-60))
                return Results.Problem(statusCode: 429, title: "Wait before requesting another code.", detail: "A new code can be sent once every 60 seconds.");
            verification = await IssueVerificationCode(user, db, emailSender, configuration, environment);
        }
        return Results.Accepted(value: verification is null
            ? new Dictionary<string, object?> { ["message"] = "If verification is pending, a new code was sent." }
            : VerificationDelivery(user!.Email, verification, "A new verification code was sent."));
    }

    private static async Task<IResult> Login(LoginRequest request, HttpContext context, AppDbContext db, IPasswordHasher<User> hasher, MfaSecurity mfa)
    {
        var email = NormalizeEmail(request.Email);
        var user = email is null ? null : await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == email);
        var password = request.Password ?? "";
        var verification = user is null
            ? hasher.VerifyHashedPassword(DummyUser, DummyPasswordHash, password)
            : hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        var now = DateTimeOffset.UtcNow;
        if (user is null || user.PasswordLoginDisabled || verification == PasswordVerificationResult.Failed || user.LockoutEnd > now)
        {
            if (user is not null && (user.LockoutEnd is null || user.LockoutEnd <= now))
            {
                user.FailedLoginCount++;
                if (user.FailedLoginCount >= MaximumFailedLogins) user.LockoutEnd = now.Add(LockoutDuration);
                await db.SaveChangesAsync();
            }
            return Results.Problem(statusCode: 401, title: "Invalid email or password.");
        }
        if (user.EmailVerifiedAt is null)
            return Results.Problem(statusCode: 403, title: "Email verification required.", detail: "Verify the six-digit code before signing in.");
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        if (user.MfaEnabledAt is not null)
            return await MfaEndpoints.BeginLogin(user, db, mfa);
        user.LastLoginAt = now;
        await IssueSession(context, db, user.Id);
        return Results.Ok(new { user.Id, user.Email, user.DisplayName });
    }

    private static async Task<IResult> Logout(HttpContext context, AppDbContext db)
    {
        var token = context.Request.Cookies[SessionCookie];
        if (!string.IsNullOrEmpty(token))
        {
            var hash = Hash(token);
            var session = await db.Sessions.SingleOrDefaultAsync(x => x.TokenHash == hash && x.RevokedAt == null);
            if (session is not null) { session.RevokedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
        }
        context.Response.Cookies.Delete(SessionCookie);
        return Results.NoContent();
    }

    private static async Task<IResult> Me(HttpContext context, AppDbContext db)
    {
        var user = await CurrentUser(context, db);
        return user is null ? Unauthorized() : Results.Ok(new { user.Id, user.Email, user.DisplayName });
    }

    private static async Task<IResult> UpdateProfile(UpdateProfileRequest request, HttpContext context, AppDbContext db)
    {
        var user = await CurrentUser(context, db);
        if (user is null) return Unauthorized();
        var displayName = request.DisplayName?.Trim();
        if (displayName is null || displayName.Length is < 2 or > 120 || displayName.Any(char.IsControl))
            return Validation("Display name must be between 2 and 120 characters.");
        if (string.Equals(displayName, user.DisplayName, StringComparison.Ordinal))
            return Results.Ok(new { user.Id, user.Email, user.DisplayName });

        var previousDisplayName = user.DisplayName;
        user.DisplayName = displayName;
        var organizationIds = await db.Memberships
            .Where(membership => membership.UserId == user.Id && membership.Organization.Status == RecordStatus.Active)
            .Select(membership => membership.OrganizationId)
            .ToListAsync();
        db.AuditEvents.AddRange(organizationIds.Select(organizationId => new AuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = user.Id,
            Action = "user.profile.updated",
            ResourceType = "user",
            ResourceId = user.Id,
            DiffJson = JsonSerializer.Serialize(new { displayName = new { before = previousDisplayName, after = displayName } })
        }));
        await db.SaveChangesAsync();
        return Results.Ok(new { user.Id, user.Email, user.DisplayName });
    }

    private static async Task<IResult> ListSessions(HttpContext context, AppDbContext db)
    {
        var current = await CurrentSession(context, db); if (current is null) return Unauthorized();
        var now = DateTimeOffset.UtcNow;
        var sessions = await db.Sessions.AsNoTracking()
            .Where(x => x.UserId == current.UserId && x.RevokedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.LastSeenAt)
            .Select(x => new { x.Id, x.UserAgent, x.CreatedAt, x.LastSeenAt, x.ExpiresAt, current = x.Id == current.Id })
            .ToListAsync();
        return Results.Ok(sessions);
    }

    private static async Task<IResult> RevokeSession(Guid sessionId, HttpContext context, AppDbContext db)
    {
        var current = await CurrentSession(context, db); if (current is null) return Unauthorized();
        var session = await db.Sessions.SingleOrDefaultAsync(x => x.Id == sessionId && x.UserId == current.UserId && x.RevokedAt == null);
        if (session is null) return NotFound();
        session.RevokedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        if (session.Id == current.Id) context.Response.Cookies.Delete(SessionCookie, new CookieOptions { Path = "/" });
        return Results.NoContent();
    }

    private static async Task<IResult> RevokeOtherSessions(HttpContext context, AppDbContext db)
    {
        var current = await CurrentSession(context, db); if (current is null) return Unauthorized();
        await db.Sessions.Where(x => x.UserId == current.UserId && x.Id != current.Id && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, DateTimeOffset.UtcNow));
        return Results.NoContent();
    }

    private static async Task<IResult> ChangePassword(ChangePasswordRequest request, HttpContext context, AppDbContext db, IPasswordHasher<User> hasher)
    {
        var current = await CurrentSession(context, db); if (current is null) return Unauthorized();
        var user = current.User;
        if (string.IsNullOrWhiteSpace(request.CurrentPassword)
            || hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
            return Results.Problem(statusCode: 401, title: "Current password is incorrect.");
        var passwordError = PasswordError(request.NewPassword, user.Email);
        if (passwordError is not null) return Validation(passwordError);
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.NewPassword!) != PasswordVerificationResult.Failed)
            return Validation("The new password must be different from the current password.");
        user.PasswordHash = hasher.HashPassword(user, request.NewPassword!);
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        await db.Sessions.Where(x => x.UserId == user.Id && x.Id != current.Id && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> ForgotPassword(ForgotPasswordRequest request, AppDbContext db, ILocalEmailSender emailSender)
    {
        var normalized = NormalizeEmail(request.Email);
        var user = normalized is null ? null : await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == normalized);
        if (user is not null)
        {
            await db.PasswordResets.Where(x => x.UserId == user.Id && x.UsedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.UsedAt, DateTimeOffset.UtcNow));
            var token = NewToken(32);
            db.PasswordResets.Add(new PasswordReset { UserId = user.Id, TokenHash = Hash(token), ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30) });
            await db.SaveChangesAsync();
            await emailSender.Send(user.Email, "Reset your Switchyard password", $"Local reset token: {token}");
        }
        return Results.Accepted(value: new { message = "If the account exists, a reset message was created." });
    }

    private static async Task<IResult> ResetPassword(ResetPasswordRequest request, AppDbContext db, IPasswordHasher<User> hasher)
    {
        if (string.IsNullOrWhiteSpace(request.Token)) return Validation("The reset token is required.");
        var reset = await db.PasswordResets.Include(x => x.User).SingleOrDefaultAsync(x => x.TokenHash == Hash(request.Token) && x.UsedAt == null && x.ExpiresAt > DateTimeOffset.UtcNow);
        if (reset is null) return Validation("The reset token is invalid or expired.");
        var passwordError = PasswordError(request.Password, reset.User.Email);
        if (passwordError is not null) return Validation(passwordError);
        reset.User.PasswordHash = hasher.HashPassword(reset.User, request.Password!);
        reset.User.FailedLoginCount = 0;
        reset.User.LockoutEnd = null;
        reset.User.EmailVerifiedAt ??= DateTimeOffset.UtcNow;
        reset.UsedAt = DateTimeOffset.UtcNow;
        await db.Sessions.Where(x => x.UserId == reset.UserId && x.RevokedAt == null).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> ListOrganizations(HttpContext context, AppDbContext db)
    {
        var user = await CurrentUser(context, db); if (user is null) return Unauthorized();
        var items = await db.Memberships.AsNoTracking().Where(x => x.UserId == user.Id && x.Organization.Status == RecordStatus.Active)
            .OrderBy(x => x.Organization.Name).Select(x => new { x.Organization.Id, x.Organization.Name, x.Organization.Slug, Role = x.Role.ToString().ToLower() }).ToListAsync();
        return Results.Ok(items);
    }

    private static async Task<IResult> CreateOrganization(CreateOrganizationRequest request, HttpContext context, AppDbContext db)
    {
        var user = await CurrentUser(context, db); if (user is null) return Unauthorized();
        var name = request.Name?.Trim(); var slug = request.Slug?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || string.IsNullOrWhiteSpace(slug) || !SlugRegex().IsMatch(slug))
            return Validation("Name and a lowercase URL key containing letters, numbers, or hyphens are required.");
        if (await db.Organizations.AnyAsync(x => x.Slug == slug)) return Results.Conflict(new { title = "That organization key is already used." });
        var organization = new Organization { Name = name, Slug = slug };
        db.Organizations.Add(organization);
        db.Memberships.Add(new Membership { Organization = organization, UserId = user.Id, Role = MembershipRole.Owner });
        db.OrganizationSubscriptions.Add(new OrganizationSubscription { Organization = organization, Plan = "community", Status = "active", Provider = "internal" });
        db.OutboxMessages.Add(new OutboxMessage { Type = "organization.created", PayloadJson = JsonSerializer.Serialize(new { organization.Id, organization.Slug }) });
        await db.SaveChangesAsync();
        return Results.Created($"/api/organizations/{organization.Id}", new { organization.Id, organization.Name, organization.Slug, role = "owner" });
    }

    private static async Task<IResult> GetOrganization(Guid organizationId, HttpContext context, AppDbContext db)
    {
        var access = await MembershipFor(context, db, organizationId); if (access is null) return NotFound();
        return Results.Ok(new { access.Organization.Id, access.Organization.Name, access.Organization.Slug, role = access.Role.ToString().ToLower() });
    }

    private static async Task<IResult> ListMembers(Guid organizationId, HttpContext context, AppDbContext db)
    {
        if (await MembershipFor(context, db, organizationId) is null) return NotFound();
        var members = await db.Memberships.AsNoTracking().Where(x => x.OrganizationId == organizationId).OrderBy(x => x.User.DisplayName)
            .Select(x => new { id = x.UserId, x.User.DisplayName, x.User.Email, role = x.Role.ToString().ToLower() }).ToListAsync();
        return Results.Ok(members);
    }

    private static async Task<IResult> ListInvitations(Guid organizationId, HttpContext context, AppDbContext db)
    {
        var actor = await MembershipFor(context, db, organizationId); if (actor is null) return NotFound();
        if (actor.Role is not (MembershipRole.Owner or MembershipRole.Admin)) return Forbidden();
        var now = DateTimeOffset.UtcNow;
        var invitations = await db.Invitations.AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && x.AcceptedAt == null && x.RevokedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id,
                x.Email,
                role = x.Role.ToString().ToLower(),
                x.ExpiresAt,
                x.CreatedAt,
                expired = x.ExpiresAt <= now
            }).ToListAsync();
        return Results.Ok(invitations);
    }

    private static async Task<IResult> InviteMember(Guid organizationId, InviteRequest request, HttpContext context, AppDbContext db, ILocalEmailSender emailSender)
    {
        var actor = await MembershipFor(context, db, organizationId); if (actor is null) return NotFound();
        if (actor.Role is not (MembershipRole.Owner or MembershipRole.Admin)) return Forbidden();
        var email = NormalizeEmail(request.Email);
        if (email is null || !TryRole(request.Role, out var role) || role == MembershipRole.Owner) return Validation("A valid email and non-owner role are required.");
        if (await db.Memberships.AnyAsync(x => x.OrganizationId == organizationId && x.User.NormalizedEmail == email)) return Results.Conflict(new { title = "This user is already a member." });
        if (await db.Invitations.AnyAsync(x => x.OrganizationId == organizationId && x.NormalizedEmail == email && x.AcceptedAt == null && x.RevokedAt == null && x.ExpiresAt > DateTimeOffset.UtcNow))
            return Results.Conflict(new { title = "A pending invitation already exists for this email." });
        var token = NewToken(32);
        var invitation = new Invitation { OrganizationId = organizationId, Email = request.Email!.Trim(), NormalizedEmail = email, Role = role, TokenHash = Hash(token), InvitedByUserId = actor.UserId, ExpiresAt = DateTimeOffset.UtcNow.AddDays(7) };
        db.Invitations.Add(invitation);
        db.AuditEvents.Add(new AuditEvent { OrganizationId = organizationId, ActorUserId = actor.UserId, Action = "member.invited", ResourceType = "invitation", ResourceId = invitation.Id, DiffJson = JsonSerializer.Serialize(new { invitation.Email, role = role.ToString().ToLowerInvariant(), invitation.ExpiresAt }) });
        await db.SaveChangesAsync();
        await emailSender.Send(invitation.Email, "Switchyard organization invitation", $"Local invitation token: {token}");
        return Results.Created($"/api/organizations/{organizationId}/invitations/{invitation.Id}", new { invitation.Id, invitation.Email, role = invitation.Role.ToString().ToLower(), invitation.ExpiresAt });
    }

    private static async Task<IResult> ResendInvitation(Guid organizationId, Guid invitationId, HttpContext context, AppDbContext db, ILocalEmailSender emailSender)
    {
        var actor = await MembershipFor(context, db, organizationId); if (actor is null) return NotFound();
        if (actor.Role is not (MembershipRole.Owner or MembershipRole.Admin)) return Forbidden();
        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.Id == invitationId && x.OrganizationId == organizationId);
        if (invitation is null) return NotFound();
        if (invitation.AcceptedAt is not null || invitation.RevokedAt is not null)
            return Results.Conflict(new { title = "Only pending invitations can be resent." });
        var token = NewToken(32);
        invitation.TokenHash = Hash(token);
        invitation.ExpiresAt = DateTimeOffset.UtcNow.AddDays(7);
        invitation.InvitedByUserId = actor.UserId;
        db.AuditEvents.Add(new AuditEvent { OrganizationId = organizationId, ActorUserId = actor.UserId, Action = "invitation.resent", ResourceType = "invitation", ResourceId = invitation.Id, DiffJson = JsonSerializer.Serialize(new { invitation.Email, invitation.ExpiresAt }) });
        await db.SaveChangesAsync();
        await emailSender.Send(invitation.Email, "Switchyard organization invitation", $"Local invitation token: {token}");
        return Results.Ok(new { invitation.Id, invitation.Email, role = invitation.Role.ToString().ToLower(), invitation.ExpiresAt, invitation.CreatedAt, expired = false });
    }

    private static async Task<IResult> RevokeInvitation(Guid organizationId, Guid invitationId, HttpContext context, AppDbContext db)
    {
        var actor = await MembershipFor(context, db, organizationId); if (actor is null) return NotFound();
        if (actor.Role is not (MembershipRole.Owner or MembershipRole.Admin)) return Forbidden();
        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.Id == invitationId && x.OrganizationId == organizationId);
        if (invitation is null) return NotFound();
        if (invitation.AcceptedAt is not null || invitation.RevokedAt is not null)
            return Results.Conflict(new { title = "Only pending invitations can be revoked." });
        invitation.RevokedAt = DateTimeOffset.UtcNow;
        db.AuditEvents.Add(new AuditEvent { OrganizationId = organizationId, ActorUserId = actor.UserId, Action = "invitation.revoked", ResourceType = "invitation", ResourceId = invitation.Id, DiffJson = JsonSerializer.Serialize(new { invitation.Email, invitation.RevokedAt }) });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> AcceptInvitation(AcceptInvitationRequest request, HttpContext context, AppDbContext db)
    {
        var user = await CurrentUser(context, db); if (user is null) return Unauthorized();
        if (string.IsNullOrWhiteSpace(request.Token)) return Validation("Invitation token is required.");
        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.TokenHash == Hash(request.Token) && x.AcceptedAt == null && x.RevokedAt == null && x.ExpiresAt > DateTimeOffset.UtcNow);
        if (invitation is null || invitation.NormalizedEmail != user.NormalizedEmail) return Validation("Invitation is invalid, expired, or belongs to another account.");
        if (!await db.Memberships.AnyAsync(x => x.OrganizationId == invitation.OrganizationId && x.UserId == user.Id))
            db.Memberships.Add(new Membership { OrganizationId = invitation.OrganizationId, UserId = user.Id, Role = invitation.Role });
        invitation.AcceptedAt = DateTimeOffset.UtcNow;
        db.AuditEvents.Add(new AuditEvent { OrganizationId = invitation.OrganizationId, ActorUserId = user.Id, Action = "invitation.accepted", ResourceType = "invitation", ResourceId = invitation.Id, DiffJson = JsonSerializer.Serialize(new { invitation.Email, role = invitation.Role.ToString().ToLowerInvariant() }) });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> ChangeMemberRole(Guid organizationId, Guid memberId, ChangeRoleRequest request, HttpContext context, AppDbContext db)
    {
        var actor = await MembershipFor(context, db, organizationId); if (actor is null) return NotFound();
        if (actor.Role is not (MembershipRole.Owner or MembershipRole.Admin)) return Forbidden();
        if (!TryRole(request.Role, out var role)) return Validation("Unknown role.");
        if (role == MembershipRole.Owner && actor.Role != MembershipRole.Owner) return Forbidden();
        var target = await db.Memberships.SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.UserId == memberId); if (target is null) return NotFound();
        if (target.Role == MembershipRole.Owner && role != MembershipRole.Owner && await db.Memberships.CountAsync(x => x.OrganizationId == organizationId && x.Role == MembershipRole.Owner) <= 1)
            return Results.Conflict(new { title = "An organization must retain at least one owner." });
        if (target.Role == MembershipRole.Owner && actor.Role != MembershipRole.Owner) return Forbidden();
        var previousRole = target.Role;
        target.Role = role;
        db.AuditEvents.Add(new AuditEvent { OrganizationId = organizationId, ActorUserId = actor.UserId, Action = "member.role.changed", ResourceType = "membership", ResourceId = memberId, DiffJson = JsonSerializer.Serialize(new { before = previousRole.ToString().ToLowerInvariant(), after = role.ToString().ToLowerInvariant() }) });
        await db.SaveChangesAsync(); return Results.NoContent();
    }

    private static async Task<IResult> RemoveMember(Guid organizationId, Guid memberId, HttpContext context, AppDbContext db)
    {
        var actor = await MembershipFor(context, db, organizationId); if (actor is null) return NotFound();
        if (actor.Role is not (MembershipRole.Owner or MembershipRole.Admin)) return Forbidden();
        var target = await db.Memberships.Include(x => x.User).SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.UserId == memberId);
        if (target is null) return NotFound();
        if (target.Role == MembershipRole.Owner && actor.Role != MembershipRole.Owner) return Forbidden();
        if (target.Role == MembershipRole.Owner && await db.Memberships.CountAsync(x => x.OrganizationId == organizationId && x.Role == MembershipRole.Owner) <= 1)
            return Results.Conflict(new { title = "An organization must retain at least one owner." });
        db.Memberships.Remove(target);
        db.AuditEvents.Add(new AuditEvent { OrganizationId = organizationId, ActorUserId = actor.UserId, Action = "member.removed", ResourceType = "membership", ResourceId = memberId, DiffJson = JsonSerializer.Serialize(new { target.User.Email, role = target.Role.ToString().ToLowerInvariant() }) });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    internal static async Task IssueSession(
        HttpContext context,
        AppDbContext db,
        Guid userId,
        string authenticationMethod = "password",
        Guid? oidcProviderId = null)
    {
        var token = NewToken(32); var lifetime = TimeSpan.FromDays(14);
        var now = DateTimeOffset.UtcNow;
        var sessionsBeyondLimit = await db.Sessions
            .Where(x => x.UserId == userId && x.RevokedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.LastSeenAt)
            .Skip(9)
            .Select(x => x.Id)
            .ToListAsync();
        if (sessionsBeyondLimit.Count > 0)
            await db.Sessions.Where(x => sessionsBeyondLimit.Contains(x.Id))
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, now));
        db.Sessions.Add(new UserSession
        {
            UserId = userId,
            TokenHash = Hash(token),
            UserAgent = CleanUserAgent(context.Request.Headers.UserAgent.ToString()),
            IpAddressHash = HashClientAddress(context),
            AuthenticationMethod = authenticationMethod,
            OidcProviderId = oidcProviderId,
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now.Add(lifetime)
        });
        await db.SaveChangesAsync();
        context.Response.Cookies.Append(SessionCookie, token, CookieOptions(context, httpOnly: true, lifetime));
    }

    internal static async Task<User?> CurrentUser(HttpContext context, AppDbContext db)
    {
        var session = await CurrentSession(context, db);
        return session?.User;
    }

    internal static async Task<UserSession?> CurrentSession(HttpContext context, AppDbContext db)
    {
        var token = context.Request.Cookies[SessionCookie]; if (string.IsNullOrWhiteSpace(token)) return null;
        var hash = Hash(token);
        var session = await db.Sessions.Include(x => x.User).SingleOrDefaultAsync(x => x.TokenHash == hash && x.RevokedAt == null && x.ExpiresAt > DateTimeOffset.UtcNow);
        if (session is not null && session.LastSeenAt < DateTimeOffset.UtcNow.AddMinutes(-5))
        {
            session.LastSeenAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        return session;
    }

    internal static async Task<Membership?> MembershipFor(HttpContext context, AppDbContext db, Guid organizationId)
    {
        var session = await CurrentSession(context, db); if (session is null) return null;
        var membership = await db.Memberships.AsNoTracking().Include(x => x.Organization).Include(x => x.User)
            .SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.UserId == session.UserId && x.Organization.Status == RecordStatus.Active);
        if (membership is null) return null;
        return await EnterpriseOidcEndpoints.SessionCanAccessOrganization(db, session, membership) ? membership : null;
    }

    private static CookieOptions CookieOptions(HttpContext context, bool httpOnly, TimeSpan lifetime) => new()
    {
        HttpOnly = httpOnly,
        Secure = context.Request.IsHttps || (!context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()
            && !context.RequestServices.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing")),
        SameSite = SameSiteMode.Lax,
        MaxAge = lifetime,
        Path = "/",
        IsEssential = true
    };
    private static string CleanUserAgent(string value)
    {
        var cleaned = value.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "Unknown client" : cleaned[..Math.Min(256, cleaned.Length)];
    }
    private static string HashClientAddress(HttpContext context)
    {
        var value = $"session-ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
        var key = context.RequestServices.GetRequiredService<IConfiguration>()["API_KEY_HASH_KEY"] ?? "local-session-metadata-key";
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(value)));
    }
    private static string? PasswordError(string? password, string? email)
    {
        if (password is null || password.Length < 12 || password.Length > 256)
            return "Password must contain between 12 and 256 characters.";
        var normalized = password.ToLowerInvariant();
        if (new[] { "password", "qwerty", "letmein", "123456", "switchyard" }.Any(normalized.Contains))
            return "Choose a password that does not contain common or product-related phrases.";
        var localPart = email?.Split('@', 2)[0];
        if (!string.IsNullOrWhiteSpace(localPart) && localPart.Length >= 4 && normalized.Contains(localPart.ToLowerInvariant()))
            return "The password must not contain the email address.";
        return null;
    }
    internal static string NewToken(int bytes) => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(bytes));

    private static async Task SeedDemoData(AppDbContext db, IPasswordHasher<User> hasher, IConfiguration configuration)
    {
        const string normalizedEmail = "DEMO@EXAMPLE.TEST";
        var password = configuration["DEMO_PASSWORD"] ?? "demo-switchyard-2026";
        if (password.Length < 12) throw new InvalidOperationException("DEMO_PASSWORD must contain at least 12 characters.");
        var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail);
        var organization = await db.Organizations.SingleOrDefaultAsync(x => x.Slug == "switchyard-demo");
        if (user is null)
        {
            user = new User { Email = "demo@example.test", NormalizedEmail = normalizedEmail, DisplayName = "Demo Owner", PasswordHash = "pending", EmailVerifiedAt = DateTimeOffset.UtcNow };
            user.PasswordHash = hasher.HashPassword(user, password); db.Users.Add(user);
        }
        else user.EmailVerifiedAt ??= DateTimeOffset.UtcNow;
        if (organization is null) { organization = new Organization { Name = "Switchyard Demo", Slug = "switchyard-demo" }; db.Organizations.Add(organization); }
        else organization.Status = RecordStatus.Active;
        if (!await db.Memberships.AnyAsync(x => x.UserId == user.Id && x.OrganizationId == organization.Id)) db.Memberships.Add(new Membership { User = user, Organization = organization, Role = MembershipRole.Owner });
        if (!await db.OrganizationSubscriptions.AnyAsync(x => x.OrganizationId == organization.Id))
            db.OrganizationSubscriptions.Add(new OrganizationSubscription { Organization = organization, Plan = "community", Status = "active", Provider = "internal" });
        await db.SaveChangesAsync();

        var project = await db.Projects.Include(x => x.Environments).SingleOrDefaultAsync(x => x.OrganizationId == organization.Id && x.Key == "demo-store");
        if (project is null)
        {
            project = new Project { OrganizationId = organization.Id, Name = "Demo Store", Key = "demo-store", Description = "Reference storefront for Switchyard SDK demonstrations." };
            project.Environments.AddRange(
                new ProjectEnvironment { Name = "Development", Key = "development", SortOrder = 10 },
                new ProjectEnvironment { Name = "Staging", Key = "staging", SortOrder = 20 },
                new ProjectEnvironment { Name = "Production", Key = "production", SortOrder = 30 });
            db.Projects.Add(project); await db.SaveChangesAsync();
        }
        else
        {
            project.Status = RecordStatus.Active;
            foreach (var environment in project.Environments) environment.Status = RecordStatus.Active;
        }

        var demoFlags = new[]
        {
            new { Key = "new-checkout", Name = "New checkout", Description = "Controls the redesigned checkout experience.", Type = FlagType.Boolean, Default = "false", Tags = "[\"checkout\",\"demo\"]", DevelopmentValue = "false", Rules = "[{\"priority\":10,\"name\":\"Demo user\",\"match\":\"all\",\"conditions\":[{\"attribute\":\"targetingKey\",\"operator\":\"equals\",\"value\":\"user-123\"}],\"value\":true,\"variant\":\"enabled\",\"percentage\":null}]" },
            new { Key = "promo-banner", Name = "Country promotion", Description = "Shows a localized promotion to customers in Mexico.", Type = FlagType.String, Default = "\"\"", Tags = "[\"localization\",\"demo\"]", DevelopmentValue = "\"\"", Rules = "[{\"priority\":10,\"name\":\"Mexico promotion\",\"match\":\"all\",\"conditions\":[{\"attribute\":\"country\",\"operator\":\"equals\",\"value\":\"MX\"}],\"value\":\"Envío gratis en pedidos mayores a $900\",\"variant\":\"mx-free-shipping\",\"percentage\":null}]" },
            new { Key = "recommendation-algorithm", Name = "Recommendation algorithm", Description = "Selects the storefront recommendation strategy.", Type = FlagType.String, Default = "\"popular\"", Tags = "[\"recommendations\",\"demo\"]", DevelopmentValue = "\"popular\"", Rules = "[{\"priority\":10,\"name\":\"Pro personalization\",\"match\":\"all\",\"conditions\":[{\"attribute\":\"plan\",\"operator\":\"equals\",\"value\":\"pro\"}],\"value\":\"personalized\",\"variant\":\"personalized\",\"percentage\":null}]" }
        };
        foreach (var seed in demoFlags)
        {
            if (await db.FeatureFlags.AnyAsync(x => x.ProjectId == project.Id && x.Key == seed.Key)) continue;
            var flag = new FeatureFlag { ProjectId = project.Id, Key = seed.Key, Name = seed.Name, Description = seed.Description, Type = seed.Type, DefaultValueJson = seed.Default, TagsJson = seed.Tags, OwnerUserId = user.Id };
            foreach (var environment in project.Environments)
            {
                var development = environment.Key == "development";
                var value = development ? seed.DevelopmentValue : seed.Default;
                var rules = development ? seed.Rules : "[]";
                flag.EnvironmentStates.Add(new FlagEnvironmentState { EnvironmentId = environment.Id, Enabled = development, ValueJson = value, RulesJson = rules, CurrentVersion = 1 });
                flag.Versions.Add(new FlagVersion { EnvironmentId = environment.Id, Version = 1, Enabled = development, ValueJson = value, RulesJson = rules, ActorUserId = user.Id, Reason = "Demo seed", DiffJson = "{\"created\":true}" });
            }
            db.FeatureFlags.Add(flag);
            db.AuditEvents.Add(new AuditEvent { OrganizationId = organization.Id, ActorUserId = user.Id, Action = "flag.created", ResourceType = "feature_flag", ResourceId = flag.Id, DiffJson = "{\"seeded\":true}", Reason = "Demo seed" });
            db.OutboxMessages.Add(new OutboxMessage { Type = "flag.created", PayloadJson = JsonSerializer.Serialize(new { flagId = flag.Id, projectId = project.Id }) });
        }

        var developmentEnvironment = project.Environments.Single(x => x.Key == "development");
        var demoSecret = configuration["DEMO_SDK_KEY"] ?? "sy_sdk_demo00000001_local-development-demo-key-change-me";
        var demoPrefix = ApiKeySecurity.Prefix(demoSecret) ?? throw new InvalidOperationException("DEMO_SDK_KEY does not use the expected sy_sdk_<12-character-prefix>_<secret> format.");
        var demoKey = await db.ApiKeys.SingleOrDefaultAsync(x => x.EnvironmentId == developmentEnvironment.Id && x.Name == "Local demo-store");
        if (demoKey is null)
            db.ApiKeys.Add(new EnvironmentApiKey { EnvironmentId = developmentEnvironment.Id, Name = "Local demo-store", Prefix = demoPrefix, SecretHash = ApiKeySecurity.Hash(demoSecret, configuration), CreatedByUserId = user.Id });
        else
        {
            // Local seed data is intentionally repeatable after an operator changes .env.
            demoKey.Prefix = demoPrefix;
            demoKey.SecretHash = ApiKeySecurity.Hash(demoSecret, configuration);
            demoKey.RevokedAt = null;
        }
        await db.SaveChangesAsync();
    }

    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string HashVerificationCode(string normalizedEmail, string code, IConfiguration configuration)
    {
        var key = configuration["API_KEY_HASH_KEY"] ?? throw new InvalidOperationException("API_KEY_HASH_KEY is required for verification codes.");
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes($"email-verification:{normalizedEmail}:{code}")));
    }
    private static async Task<VerificationIssue> IssueVerificationCode(User user, AppDbContext db, ILocalEmailSender emailSender, IConfiguration configuration, IHostEnvironment environment)
    {
        var now = DateTimeOffset.UtcNow;
        await db.EmailVerificationChallenges.Where(x => x.UserId == user.Id && x.UsedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.UsedAt, now));
        var configuredCode = configuration["EMAIL_VERIFICATION_FIXED_CODE"];
        var code = configuredCode is not null && Regex.IsMatch(configuredCode, "^\\d{6}$")
            ? configuredCode
            : RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var expiresAt = now.AddMinutes(10);
        db.EmailVerificationChallenges.Add(new EmailVerificationChallenge
        {
            UserId = user.Id,
            CodeHash = HashVerificationCode(user.NormalizedEmail, code, configuration),
            ExpiresAt = expiresAt,
            LastSentAt = now
        });
        await db.SaveChangesAsync();
        await emailSender.Send(user.Email, "Verify your Switchyard account", $"Your Switchyard verification code is {code}. It expires in 10 minutes. If you did not request this account, ignore this message.");
        return new VerificationIssue(
            expiresAt,
            environment.IsDevelopment()
                && emailSender is FileEmailSender
                && string.IsNullOrWhiteSpace(configuration["EMAIL_VERIFICATION_FIXED_CODE"])
                ? code
                : null);
    }
    private static Dictionary<string, object?> VerificationDelivery(string email, VerificationIssue verification, string message)
    {
        var payload = new Dictionary<string, object?>
        {
            ["email"] = email,
            ["verificationRequired"] = true,
            ["expiresAt"] = verification.ExpiresAt,
            ["delivery"] = verification.DevelopmentCode is null ? "email" : "local-preview",
            ["message"] = message
        };
        if (verification.DevelopmentCode is not null)
            payload["developmentCode"] = verification.DevelopmentCode;
        return payload;
    }
    internal static string? NormalizeEmail(string? email) => string.IsNullOrWhiteSpace(email) || !email.Contains('@') || email.Length > 320 ? null : email.Trim().ToUpperInvariant();
    private static bool TryRole(string? value, out MembershipRole role) => Enum.TryParse(value, true, out role);
    internal static IResult Validation(string detail) => Results.Problem(statusCode: 400, title: "Validation failed.", detail: detail);
    internal static IResult Unauthorized() => Results.Problem(statusCode: 401, title: "Authentication required.");
    internal static IResult Forbidden() => Results.Problem(statusCode: 403, title: "This role cannot perform the requested action.");
    internal static IResult NotFound() => Results.Problem(statusCode: 404, title: "Resource not found.");
    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)] private static partial Regex SlugRegex();
}

public interface ILocalEmailSender { Task Send(string recipient, string subject, string body); }
public sealed class FileEmailSender(IConfiguration configuration) : ILocalEmailSender
{
    public async Task Send(string recipient, string subject, string body)
    {
        var path = configuration["MAIL_OUTBOX_PATH"] ?? configuration["MailOutboxPath"] ?? "../../infra/mail/outbox";
        Directory.CreateDirectory(path);
        var file = Path.Combine(path, $"{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.eml");
        await File.WriteAllTextAsync(file, $"To: {recipient}\nSubject: {subject}\n\n{body}\n");
    }
}

public sealed class ResendEmailSender(IConfiguration configuration, IHttpClientFactory httpClients) : ILocalEmailSender
{
    public async Task Send(string recipient, string subject, string body)
    {
        var apiKey = configuration["RESEND_API_KEY"] ?? throw new InvalidOperationException("RESEND_API_KEY is required.");
        var sender = configuration["EMAIL_FROM"] ?? throw new InvalidOperationException("EMAIL_FROM is required.");
        using var request = new HttpRequestMessage(HttpMethod.Post, "emails")
        {
            Content = JsonContent.Create(new { from = sender, to = new[] { recipient }, subject, text = body })
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", $"switchyard-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{recipient}:{subject}:{body}")))[..40]}");
        using var response = await httpClients.CreateClient("email").SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("The configured email provider rejected the message.");
    }
}

public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);
public sealed record VerifyEmailRequest(string? Email, string? Code);
public sealed record ResendVerificationRequest(string? Email);
public sealed record VerificationIssue(DateTimeOffset ExpiresAt, string? DevelopmentCode);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record UpdateProfileRequest(string? DisplayName);
public sealed record ForgotPasswordRequest(string? Email);
public sealed record ResetPasswordRequest(string? Token, string? Password);
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public sealed record CreateOrganizationRequest(string? Name, string? Slug);
public sealed record InviteRequest(string? Email, string? Role);
public sealed record AcceptInvitationRequest(string? Token);
public sealed record ChangeRoleRequest(string? Role);

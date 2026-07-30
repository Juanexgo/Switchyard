using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Switchyard.Api;

public static class SecurityAssessmentEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/organizations/{organizationId:guid}/security/assessments", Run)
            .RequireRateLimiting("security-assessment");
    }

    private static async Task<IResult> Run(
        Guid organizationId,
        SecurityAssessmentRequest request,
        HttpContext context,
        AppDbContext db,
        IHttpClientFactory httpClients,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (membership.Role is not (MembershipRole.Owner or MembershipRole.Admin)) return Program.Forbidden();
        if (!request.AuthorizationConfirmed)
            return Program.Validation("Written authorization must be confirmed before an assessment can run.");
        if (!string.Equals(request.TargetId, "demo-store", StringComparison.Ordinal))
            return Program.Validation("The requested target is not in this organization's verified target registry.");
        if (string.IsNullOrWhiteSpace(request.EngagementName) || request.EngagementName.Trim().Length > 120)
            return Program.Validation("Provide an engagement name of 120 characters or fewer.");

        var configuredUrl = configuration["SECURITY_ASSESSMENT_DEMO_URL"];
        if (!Uri.TryCreate(configuredUrl, UriKind.Absolute, out var target)
            || target.Scheme is not ("http" or "https"))
            return Results.Problem(statusCode: 503, title: "Assessment target is unavailable.");

        var assessmentId = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;
        var timer = Stopwatch.StartNew();
        var checks = new List<SecurityCheck>();
        try
        {
            using var response = await httpClients.CreateClient("security-assessment").GetAsync(target, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            checks.Add(Check("reachability", "Target responds", response.IsSuccessStatusCode,
                $"HTTP {(int)response.StatusCode} {response.StatusCode}"));
            checks.Add(Check("transport", "Encrypted transport", target.Scheme == Uri.UriSchemeHttps,
                target.Scheme == Uri.UriSchemeHttps ? "HTTPS is enabled." : "HTTP is acceptable only for this isolated local lab."));
            checks.Add(HeaderCheck(response, "Content-Security-Policy", "Content Security Policy"));
            checks.Add(HeaderCheck(response, "X-Content-Type-Options", "MIME sniffing protection"));
            checks.Add(HeaderCheck(response, "X-Frame-Options", "Clickjacking protection"));
            checks.Add(HeaderCheck(response, "Referrer-Policy", "Referrer policy"));
            checks.Add(HeaderCheck(response, "Permissions-Policy", "Browser permissions policy"));

            var disclosed = response.Headers.Server.Count > 0 || response.Headers.TryGetValues("X-Powered-By", out _);
            checks.Add(Check("disclosure", "Technology disclosure", !disclosed,
                disclosed ? "A Server or X-Powered-By header is exposed." : "No Server or X-Powered-By header was exposed."));

            using var missingResponse = await httpClients.CreateClient("security-assessment")
                .GetAsync(new Uri(target, "/switchyard-security-assessment-not-found"), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            checks.Add(Check("error-handling", "Unknown-route handling", missingResponse.StatusCode == HttpStatusCode.NotFound,
                $"Unknown route returned HTTP {(int)missingResponse.StatusCode}."));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Results.Problem(statusCode: 504, title: "Assessment target timed out.", detail: "No additional traffic was sent.");
        }
        catch (HttpRequestException)
        {
            return Results.Problem(statusCode: 502, title: "Assessment target could not be reached.", detail: "Confirm that the verified lab target is running.");
        }

        timer.Stop();
        var passed = checks.Count(check => check.Status == "pass");
        var warnings = checks.Count - passed;
        var user = await Program.CurrentUser(context, db);
        db.AuditEvents.Add(new AuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = user!.Id,
            Action = "security.assessment.executed",
            ResourceType = "security-assessment",
            ResourceId = assessmentId,
            Reason = request.EngagementName.Trim(),
            DiffJson = JsonSerializer.Serialize(new
            {
                targetId = request.TargetId,
                checkCount = checks.Count,
                passed,
                warnings,
                authorizationConfirmed = true
            })
        });
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new SecurityAssessmentResult(
            assessmentId,
            request.EngagementName.Trim(),
            "Demo Store · isolated local target",
            "completed",
            startedAt,
            timer.Elapsed.TotalMilliseconds,
            passed,
            warnings,
            checks));
    }

    private static SecurityCheck HeaderCheck(HttpResponseMessage response, string header, string title)
    {
        var present = response.Headers.Contains(header) || response.Content.Headers.Contains(header);
        return Check($"header:{header.ToLowerInvariant()}", title, present,
            present ? $"{header} is present." : $"{header} is missing.");
    }

    private static SecurityCheck Check(string id, string title, bool passed, string evidence) =>
        new(id, title, passed ? "pass" : "warning", evidence);
}

public sealed record SecurityAssessmentRequest(
    string? EngagementName,
    string? TargetId,
    bool AuthorizationConfirmed);

public sealed record SecurityAssessmentResult(
    Guid Id,
    string EngagementName,
    string Target,
    string Status,
    DateTimeOffset StartedAt,
    double DurationMs,
    int Passed,
    int Warnings,
    IReadOnlyList<SecurityCheck> Checks);

public sealed record SecurityCheck(string Id, string Title, string Status, string Evidence);

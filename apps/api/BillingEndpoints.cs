using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Switchyard.Api;

public static class BillingEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/billing/plans", Plans);
        app.MapGet("/api/organizations/{organizationId:guid}/billing", GetBilling);
        app.MapPost("/api/organizations/{organizationId:guid}/billing/checkout", CreateCheckout);
        app.MapPost("/api/organizations/{organizationId:guid}/billing/portal", CreatePortal);
        app.MapPost("/api/billing/webhooks/stripe", StripeWebhook);
    }

    private static IResult Plans(IConfiguration configuration) => Results.Ok(new[]
    {
        new { id = "community", name = "Community", price = "US$0", interval = "forever", audience = "For builders and self-hosted teams", description = "The complete feature-management core on infrastructure you control.", features = new[] { "Boolean, text, number and JSON flags", "Node, React, Python and OpenFeature", "Deterministic targeting and rollouts", "Audit, versions and rollback", "AI copilot with your own provider key" }, checkoutAvailable = false },
        new { id = "pro", name = "Pro", price = "US$49", interval = "organization / month", audience = "For startups shipping every week", description = "A predictable commercial workspace with guided adoption and AI-assisted targeting.", features = new[] { "Everything in Community", "AI targeting copilot", "Spanish or English onboarding", "Hosted billing and organization ownership", "Early-access cloud operations" }, checkoutAvailable = PlanCheckoutConfigured(configuration, "pro") },
        new { id = "business", name = "Business", price = "US$149", interval = "organization / month", audience = "For multi-team delivery programs", description = "Operational and security guidance for teams that need stronger release governance.", features = new[] { "Everything in Pro", "Security Center and assessment workflow", "BYOC hardening design review", "Pentest design-partner pathway", "Priority adoption planning" }, checkoutAvailable = PlanCheckoutConfigured(configuration, "business") }
    });

    private static async Task<IResult> GetBilling(Guid organizationId, HttpContext context, AppDbContext db, IConfiguration configuration)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        var subscription = await db.OrganizationSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId);
        if (subscription is null)
            return Results.Ok(new { plan = "community", status = "active", provider = "internal", checkoutAvailable = BillingConfigured(configuration), checkoutPlans = ConfiguredCheckoutPlans(configuration), canManage = membership.Role == MembershipRole.Owner });
        return Results.Ok(new
        {
            subscription.Plan,
            subscription.Status,
            subscription.Provider,
            subscription.CurrentPeriodEnd,
            checkoutAvailable = BillingConfigured(configuration),
            checkoutPlans = ConfiguredCheckoutPlans(configuration),
            canManage = membership.Role == MembershipRole.Owner,
            portalAvailable = subscription.Provider == "stripe" && subscription.ProviderCustomerId != null
        });
    }

    private static async Task<IResult> CreateCheckout(
        Guid organizationId,
        CheckoutRequest request,
        HttpContext context,
        AppDbContext db,
        IHttpClientFactory httpClients,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (membership.Role != MembershipRole.Owner) return Program.Forbidden();
        var plan = request.Plan?.Trim().ToLowerInvariant();
        if (plan is not ("pro" or "business"))
            return Program.Validation("Hosted checkout is available for the Pro and Business plans.");
        if (!PlanCheckoutConfigured(configuration, plan))
            return Results.Problem(statusCode: 503, title: "Hosted billing is not configured for this plan.", detail: $"Add the Stripe {plan} price and signing credentials to enable real subscription checkout.");
        var user = await Program.CurrentUser(context, db);
        var origin = FirstWebOrigin(configuration);
        var values = new Dictionary<string, string>
        {
            ["mode"] = "subscription",
            ["line_items[0][price]"] = PriceId(configuration, plan)!,
            ["line_items[0][quantity]"] = "1",
            ["success_url"] = $"{origin}/organizations/{organizationId}/billing?checkout=success",
            ["cancel_url"] = $"{origin}/organizations/{organizationId}/billing?checkout=cancelled",
            ["client_reference_id"] = organizationId.ToString(),
            ["customer_email"] = user!.Email,
            ["metadata[organization_id]"] = organizationId.ToString(),
            ["metadata[plan]"] = plan,
            ["subscription_data[metadata][organization_id]"] = organizationId.ToString(),
            ["subscription_data[metadata][plan]"] = plan,
            ["allow_promotion_codes"] = "true"
        };
        using var stripeRequest = StripeRequest(HttpMethod.Post, "checkout/sessions", configuration, values);
        stripeRequest.Headers.TryAddWithoutValidation("Idempotency-Key", $"switchyard-checkout-{organizationId}-{plan}");
        using var response = await httpClients.CreateClient("stripe").SendAsync(stripeRequest, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            return Results.Problem(statusCode: 502, title: "Checkout provider rejected the request.", detail: StripeError(payload));
        using var document = JsonDocument.Parse(payload);
        var url = document.RootElement.GetProperty("url").GetString();
        return string.IsNullOrWhiteSpace(url)
            ? Results.Problem(statusCode: 502, title: "Checkout provider returned no hosted URL.")
            : Results.Ok(new { url });
    }

    private static async Task<IResult> CreatePortal(
        Guid organizationId,
        HttpContext context,
        AppDbContext db,
        IHttpClientFactory httpClients,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var membership = await Program.MembershipFor(context, db, organizationId);
        if (membership is null) return Program.NotFound();
        if (membership.Role != MembershipRole.Owner) return Program.Forbidden();
        var subscription = await db.OrganizationSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId);
        if (subscription?.ProviderCustomerId is null || !BillingConfigured(configuration))
            return Results.Conflict(new { title = "No hosted subscription is available to manage." });
        var values = new Dictionary<string, string>
        {
            ["customer"] = subscription.ProviderCustomerId,
            ["return_url"] = $"{FirstWebOrigin(configuration)}/organizations/{organizationId}/billing"
        };
        using var stripeRequest = StripeRequest(HttpMethod.Post, "billing_portal/sessions", configuration, values);
        using var response = await httpClients.CreateClient("stripe").SendAsync(stripeRequest, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            return Results.Problem(statusCode: 502, title: "Billing portal is unavailable.", detail: StripeError(payload));
        using var document = JsonDocument.Parse(payload);
        return Results.Ok(new { url = document.RootElement.GetProperty("url").GetString() });
    }

    private static async Task<IResult> StripeWebhook(HttpContext context, AppDbContext db, IConfiguration configuration)
    {
        var secret = configuration["STRIPE_WEBHOOK_SECRET"];
        if (string.IsNullOrWhiteSpace(secret))
            return Results.Problem(statusCode: 503, title: "Billing webhook is not configured.");
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(context.RequestAborted);
        if (!ValidStripeSignature(body, context.Request.Headers["Stripe-Signature"].ToString(), secret))
            return Results.Problem(statusCode: 400, title: "Invalid webhook signature.");
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var eventId = root.GetProperty("id").GetString()!;
        var eventType = root.GetProperty("type").GetString()!;
        if (await db.BillingWebhookEvents.AnyAsync(x => x.Provider == "stripe" && x.EventId == eventId))
            return Results.Ok(new { received = true, duplicate = true });

        var stripeObject = root.GetProperty("data").GetProperty("object");
        var organizationText = ReadString(stripeObject, "client_reference_id") ?? ReadMetadata(stripeObject, "organization_id");
        if (Guid.TryParse(organizationText, out var organizationId)
            && await db.Organizations.AnyAsync(x => x.Id == organizationId))
        {
            var subscription = await db.OrganizationSubscriptions.SingleOrDefaultAsync(x => x.OrganizationId == organizationId)
                ?? new OrganizationSubscription { OrganizationId = organizationId, Plan = "community", Status = "active", Provider = "internal" };
            if (subscription.Id != Guid.Empty && db.Entry(subscription).State == EntityState.Detached)
                db.OrganizationSubscriptions.Add(subscription);
            var requestedPlan = ReadMetadata(stripeObject, "plan");
            subscription.Plan = eventType == "customer.subscription.deleted"
                ? "community"
                : requestedPlan is "pro" or "business" ? requestedPlan : "business";
            subscription.Status = eventType == "customer.subscription.deleted" ? "cancelled" : ReadString(stripeObject, "status") ?? "active";
            subscription.Provider = "stripe";
            subscription.ProviderCustomerId = ReadString(stripeObject, "customer") ?? subscription.ProviderCustomerId;
            subscription.ProviderSubscriptionId = ReadString(stripeObject, "subscription") ?? ReadString(stripeObject, "id");
            var period = ReadLong(stripeObject, "current_period_end");
            subscription.CurrentPeriodEnd = period is null ? subscription.CurrentPeriodEnd : DateTimeOffset.FromUnixTimeSeconds(period.Value);
            subscription.UpdatedAt = DateTimeOffset.UtcNow;
            db.AuditEvents.Add(new AuditEvent
            {
                OrganizationId = organizationId,
                ActorUserId = await db.Memberships.Where(x => x.OrganizationId == organizationId && x.Role == MembershipRole.Owner).Select(x => x.UserId).FirstAsync(),
                Action = "billing.subscription.updated",
                ResourceType = "organization-subscription",
                ResourceId = subscription.Id,
                Reason = eventType,
                DiffJson = JsonSerializer.Serialize(new { subscription.Plan, subscription.Status, provider = "stripe" })
            });
        }
        db.BillingWebhookEvents.Add(new BillingWebhookEvent { Provider = "stripe", EventId = eventId, EventType = eventType });
        await db.SaveChangesAsync();
        return Results.Ok(new { received = true });
    }

    private static HttpRequestMessage StripeRequest(HttpMethod method, string path, IConfiguration configuration, Dictionary<string, string> values)
    {
        var request = new HttpRequestMessage(method, path) { Content = new FormUrlEncodedContent(values) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", configuration["STRIPE_SECRET_KEY"]);
        return request;
    }

    private static bool BillingConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration["STRIPE_SECRET_KEY"])
        && !string.IsNullOrWhiteSpace(configuration["STRIPE_WEBHOOK_SECRET"])
        && ConfiguredCheckoutPlans(configuration).Length > 0;

    private static bool PlanCheckoutConfigured(IConfiguration configuration, string plan) =>
        !string.IsNullOrWhiteSpace(configuration["STRIPE_SECRET_KEY"])
        && !string.IsNullOrWhiteSpace(configuration["STRIPE_WEBHOOK_SECRET"])
        && !string.IsNullOrWhiteSpace(PriceId(configuration, plan));

    private static string? PriceId(IConfiguration configuration, string plan) => plan switch
    {
        "pro" => configuration["STRIPE_PRO_PRICE_ID"],
        "business" => configuration["STRIPE_BUSINESS_PRICE_ID"] ?? configuration["STRIPE_TEAM_PRICE_ID"],
        _ => null
    };

    private static string[] ConfiguredCheckoutPlans(IConfiguration configuration) =>
        new[] { "pro", "business" }.Where(plan => PlanCheckoutConfigured(configuration, plan)).ToArray();

    private static string FirstWebOrigin(IConfiguration configuration) =>
        (configuration["WEB_ORIGINS"] ?? configuration["WEB_ORIGIN"] ?? "http://localhost:3000")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0].TrimEnd('/');

    private static bool ValidStripeSignature(string body, string header, string secret)
    {
        var parts = header.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2)).Where(part => part.Length == 2).ToLookup(part => part[0], part => part[1]);
        if (!long.TryParse(parts["t"].FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp)
            || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - timestamp) > 300) return false;
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
        return parts["v1"].Any(value =>
        {
            try { return CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(value)); }
            catch (FormatException) { return false; }
        });
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long? ReadLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : null;
    private static string? ReadMetadata(JsonElement element, string name) =>
        element.TryGetProperty("metadata", out var metadata) ? ReadString(metadata, name) : null;
    private static string StripeError(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.GetProperty("error").GetProperty("message").GetString() ?? "The provider returned an error.";
        }
        catch { return "The provider returned an error."; }
    }
}

public sealed record CheckoutRequest(string? Plan);

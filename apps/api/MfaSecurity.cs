using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Switchyard.Api;

public sealed class MfaSecurity(IConfiguration configuration, IHostEnvironment environment, TimeProvider timeProvider)
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
    public string NewChallengeToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    public string HashToken(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);
    public string DisplaySecret(byte[] secret) => Base32Encode(secret);

    public string ProvisioningUri(User user, byte[] secret)
    {
        var issuer = Uri.EscapeDataString("Switchyard");
        var account = Uri.EscapeDataString(user.Email);
        return $"otpauth://totp/{issuer}:{account}?secret={Base32Encode(secret)}&issuer={issuer}&algorithm=SHA1&digits=6&period=30";
    }

    public string Protect(byte[] plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(EncryptionKey(), tag.Length);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, Encoding.UTF8.GetBytes("switchyard:mfa:v1"));
        return $"v1.{WebEncoders.Base64UrlEncode(nonce)}.{WebEncoders.Base64UrlEncode(ciphertext)}.{WebEncoders.Base64UrlEncode(tag)}";
    }

    public byte[] Unprotect(string protectedValue)
    {
        var parts = protectedValue.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4 || parts[0] != "v1") throw new CryptographicException("Unknown MFA secret format.");
        var nonce = WebEncoders.Base64UrlDecode(parts[1]);
        var ciphertext = WebEncoders.Base64UrlDecode(parts[2]);
        var tag = WebEncoders.Base64UrlDecode(parts[3]);
        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(EncryptionKey(), tag.Length);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, Encoding.UTF8.GetBytes("switchyard:mfa:v1"));
        return plaintext;
    }

    public bool TryVerifyTotp(byte[] secret, string? code, out long acceptedStep, long? newerThan = null)
    {
        acceptedStep = 0;
        if (code is null || !Regex.IsMatch(code, "^\\d{6}$", RegexOptions.CultureInvariant)) return false;
        var currentStep = UtcNow.ToUnixTimeSeconds() / 30;
        for (var offset = -1; offset <= 1; offset++)
        {
            var step = currentStep + offset;
            if (newerThan is not null && step <= newerThan) continue;
            var expected = Totp(secret, step);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(code))) continue;
            acceptedStep = step;
            return true;
        }
        return false;
    }

    public IReadOnlyList<string> NewRecoveryCodes(int count = 10)
    {
        var result = new List<string>(count);
        while (result.Count < count)
        {
            var bytes = RandomNumberGenerator.GetBytes(10);
            var characters = bytes.Select(value => RecoveryAlphabet[value % RecoveryAlphabet.Length]).ToArray();
            var code = $"{new string(characters[..5])}-{new string(characters[5..])}";
            if (!result.Contains(code, StringComparer.Ordinal)) result.Add(code);
        }
        return result;
    }

    public string HashRecoveryCode(Guid userId, string code)
    {
        var normalized = NormalizeRecoveryCode(code);
        var key = configuration["API_KEY_HASH_KEY"] ?? throw new InvalidOperationException("API_KEY_HASH_KEY is required.");
        return Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(key),
            Encoding.UTF8.GetBytes($"mfa-recovery:{userId:N}:{normalized}")));
    }

    public static string NormalizeRecoveryCode(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private byte[] EncryptionKey()
    {
        var configured = configuration["MFA_ENCRYPTION_KEY"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            try
            {
                var decoded = Convert.FromBase64String(configured);
                if (decoded.Length == 32) return decoded;
            }
            catch (FormatException) { }
            throw new InvalidOperationException("MFA_ENCRYPTION_KEY must be a base64-encoded 32-byte key.");
        }
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("MFA_ENCRYPTION_KEY is required outside development.");
        var localPepper = configuration["API_KEY_HASH_KEY"] ?? "switchyard-local-mfa-development-key";
        return SHA256.HashData(Encoding.UTF8.GetBytes($"switchyard:mfa:local:{localPepper}"));
    }

    private static string Totp(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var digest = HMACSHA1.HashData(secret, counter);
        var offset = digest[^1] & 0x0f;
        var value = ((digest[offset] & 0x7f) << 24)
                    | (digest[offset + 1] << 16)
                    | (digest[offset + 2] << 8)
                    | digest[offset + 3];
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string Base32Encode(ReadOnlySpan<byte> data)
    {
        var output = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                output.Append(Base32Alphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }
        if (bitsLeft > 0) output.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 31]);
        return output.ToString();
    }
}

public static class MfaEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/auth/mfa", Status);
        app.MapPost("/api/auth/mfa/enrollment", BeginEnrollment).RequireRateLimiting("auth");
        app.MapPost("/api/auth/mfa/enrollment/confirm", ConfirmEnrollment).RequireRateLimiting("auth");
        app.MapPost("/api/auth/mfa/verify", VerifyLogin).RequireRateLimiting("auth");
        app.MapPost("/api/auth/mfa/recovery-codes", RegenerateRecoveryCodes).RequireRateLimiting("auth");
        app.MapDelete("/api/auth/mfa", Disable).RequireRateLimiting("auth");
    }

    internal static async Task<IResult> BeginLogin(User user, AppDbContext db, MfaSecurity security)
    {
        var now = security.UtcNow;
        await db.MfaLoginChallenges.Where(item => item.UserId == user.Id && item.UsedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.UsedAt, now));
        var token = security.NewChallengeToken();
        db.MfaLoginChallenges.Add(new MfaLoginChallenge
        {
            UserId = user.Id,
            TokenHash = security.HashToken(token),
            ExpiresAt = now.AddMinutes(5)
        });
        await db.SaveChangesAsync();
        return Results.Accepted(value: new
        {
            requiresMfa = true,
            challengeToken = token,
            expiresAt = now.AddMinutes(5),
            methods = new[] { "totp", "recovery-code" }
        });
    }

    private static async Task<IResult> Status(HttpContext context, AppDbContext db)
    {
        var session = await Program.CurrentSession(context, db);
        if (session is null) return Program.Unauthorized();
        var recoveryCodesRemaining = session.User.MfaEnabledAt is null
            ? 0
            : await db.MfaRecoveryCodes.CountAsync(item => item.UserId == session.UserId && item.UsedAt == null);
        return Results.Ok(new
        {
            enabled = session.User.MfaEnabledAt is not null,
            session.User.MfaEnabledAt,
            recoveryCodesRemaining
        });
    }

    private static async Task<IResult> BeginEnrollment(
        MfaPasswordRequest request,
        HttpContext context,
        AppDbContext db,
        IPasswordHasher<User> hasher,
        MfaSecurity security)
    {
        var session = await Program.CurrentSession(context, db);
        if (session is null) return Program.Unauthorized();
        if (session.User.MfaEnabledAt is not null)
            return Results.Conflict(new { title = "Multi-factor authentication is already enabled." });
        if (string.IsNullOrWhiteSpace(request.CurrentPassword)
            || hasher.VerifyHashedPassword(session.User, session.User.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
            return Results.Problem(statusCode: 401, title: "Current password is incorrect.");

        var secret = security.NewSecret();
        var enrollment = await db.MfaEnrollments.SingleOrDefaultAsync(item => item.UserId == session.UserId);
        if (enrollment is null)
        {
            enrollment = new MfaEnrollment
            {
                UserId = session.UserId,
                SecretCiphertext = security.Protect(secret),
                ExpiresAt = security.UtcNow.AddMinutes(10)
            };
            db.MfaEnrollments.Add(enrollment);
        }
        else
        {
            enrollment.SecretCiphertext = security.Protect(secret);
            enrollment.ExpiresAt = security.UtcNow.AddMinutes(10);
            enrollment.CreatedAt = security.UtcNow;
        }
        await db.SaveChangesAsync();
        return Results.Ok(new
        {
            secret = security.DisplaySecret(secret),
            provisioningUri = security.ProvisioningUri(session.User, secret),
            enrollment.ExpiresAt
        });
    }

    private static async Task<IResult> ConfirmEnrollment(
        MfaCodeRequest request,
        HttpContext context,
        AppDbContext db,
        MfaSecurity security)
    {
        var session = await Program.CurrentSession(context, db);
        if (session is null) return Program.Unauthorized();
        if (session.User.MfaEnabledAt is not null)
            return Results.Conflict(new { title = "Multi-factor authentication is already enabled." });
        var enrollment = await db.MfaEnrollments.SingleOrDefaultAsync(item =>
            item.UserId == session.UserId && item.ExpiresAt > security.UtcNow);
        if (enrollment is null) return Program.Validation("The MFA enrollment expired. Start again.");
        byte[] secret;
        try { secret = security.Unprotect(enrollment.SecretCiphertext); }
        catch (CryptographicException) { return Results.Problem(statusCode: 500, title: "The MFA enrollment cannot be decrypted."); }
        if (!security.TryVerifyTotp(secret, request.Code, out var acceptedStep))
            return Program.Validation("Enter the current six-digit code from your authenticator.");

        var recoveryCodes = security.NewRecoveryCodes();
        session.User.MfaSecretCiphertext = enrollment.SecretCiphertext;
        session.User.MfaEnabledAt = security.UtcNow;
        session.User.MfaLastAcceptedStep = acceptedStep;
        db.MfaEnrollments.Remove(enrollment);
        await db.MfaRecoveryCodes.Where(item => item.UserId == session.UserId).ExecuteDeleteAsync();
        db.MfaRecoveryCodes.AddRange(recoveryCodes.Select(code => new MfaRecoveryCode
        {
            UserId = session.UserId,
            CodeHash = security.HashRecoveryCode(session.UserId, code)
        }));
        await RevokeOtherSessionsAndAudit(db, session, "user.mfa.enabled", security.UtcNow);
        await db.SaveChangesAsync();
        return Results.Ok(new
        {
            enabled = true,
            recoveryCodes,
            notice = "Store these recovery codes now. Switchyard will not display them again."
        });
    }

    private static async Task<IResult> VerifyLogin(
        MfaChallengeRequest request,
        HttpContext context,
        AppDbContext db,
        MfaSecurity security)
    {
        if (string.IsNullOrWhiteSpace(request.ChallengeToken) || string.IsNullOrWhiteSpace(request.Code))
            return Program.Validation("The MFA challenge and code are required.");
        var now = security.UtcNow;
        var challenge = await db.MfaLoginChallenges.Include(item => item.User).SingleOrDefaultAsync(item =>
            item.TokenHash == security.HashToken(request.ChallengeToken) && item.UsedAt == null && item.ExpiresAt > now);
        if (challenge is null || challenge.FailedAttempts >= 5)
            return Results.Problem(statusCode: 401, title: "The MFA challenge is invalid or expired.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        var accepted = await VerifySecondFactor(challenge.User, request.Code, db, security, enforceTotpReplayProtection: true);
        if (!accepted)
        {
            challenge.FailedAttempts++;
            if (challenge.FailedAttempts >= 5) challenge.UsedAt = now;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Problem(statusCode: 401, title: "The authentication code is invalid or already used.");
        }
        challenge.UsedAt = now;
        challenge.User.FailedLoginCount = 0;
        challenge.User.LockoutEnd = null;
        challenge.User.LastLoginAt = now;
        await db.SaveChangesAsync();
        await Program.IssueSession(context, db, challenge.UserId, "mfa");
        await transaction.CommitAsync();
        return Results.Ok(new { challenge.User.Id, challenge.User.Email, challenge.User.DisplayName });
    }

    private static async Task<IResult> RegenerateRecoveryCodes(
        [FromBody] MfaProtectedActionRequest request,
        HttpContext context,
        AppDbContext db,
        IPasswordHasher<User> hasher,
        MfaSecurity security)
    {
        var session = await Program.CurrentSession(context, db);
        if (session is null) return Program.Unauthorized();
        var validation = await ValidateProtectedAction(request, session.User, db, hasher, security);
        if (validation is not null) return validation;
        var recoveryCodes = security.NewRecoveryCodes();
        await db.MfaRecoveryCodes.Where(item => item.UserId == session.UserId).ExecuteDeleteAsync();
        db.MfaRecoveryCodes.AddRange(recoveryCodes.Select(code => new MfaRecoveryCode
        {
            UserId = session.UserId,
            CodeHash = security.HashRecoveryCode(session.UserId, code)
        }));
        await RevokeOtherSessionsAndAudit(db, session, "user.mfa.recovery_codes.regenerated", security.UtcNow);
        await db.SaveChangesAsync();
        return Results.Ok(new
        {
            recoveryCodes,
            notice = "Previous recovery codes are invalid. Store this replacement set now."
        });
    }

    private static async Task<IResult> Disable(
        [FromBody] MfaProtectedActionRequest request,
        HttpContext context,
        AppDbContext db,
        IPasswordHasher<User> hasher,
        MfaSecurity security)
    {
        var session = await Program.CurrentSession(context, db);
        if (session is null) return Program.Unauthorized();
        var validation = await ValidateProtectedAction(request, session.User, db, hasher, security);
        if (validation is not null) return validation;
        session.User.MfaEnabledAt = null;
        session.User.MfaSecretCiphertext = null;
        session.User.MfaLastAcceptedStep = null;
        await db.MfaRecoveryCodes.Where(item => item.UserId == session.UserId).ExecuteDeleteAsync();
        await db.MfaLoginChallenges.Where(item => item.UserId == session.UserId && item.UsedAt == null).ExecuteDeleteAsync();
        await RevokeOtherSessionsAndAudit(db, session, "user.mfa.disabled", security.UtcNow);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult?> ValidateProtectedAction(
        MfaProtectedActionRequest request,
        User user,
        AppDbContext db,
        IPasswordHasher<User> hasher,
        MfaSecurity security)
    {
        if (user.MfaEnabledAt is null || string.IsNullOrWhiteSpace(user.MfaSecretCiphertext))
            return Results.Conflict(new { title = "Multi-factor authentication is not enabled." });
        if (string.IsNullOrWhiteSpace(request.CurrentPassword)
            || hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
            return Results.Problem(statusCode: 401, title: "Current password is incorrect.");
        return await VerifySecondFactor(user, request.Code ?? "", db, security, enforceTotpReplayProtection: false)
            ? null
            : Results.Problem(statusCode: 401, title: "The authentication code is invalid.");
    }

    private static async Task<bool> VerifySecondFactor(
        User user,
        string code,
        AppDbContext db,
        MfaSecurity security,
        bool enforceTotpReplayProtection)
    {
        if (Regex.IsMatch(code, "^\\d{6}$", RegexOptions.CultureInvariant))
        {
            if (string.IsNullOrWhiteSpace(user.MfaSecretCiphertext)) return false;
            byte[] secret;
            try { secret = security.Unprotect(user.MfaSecretCiphertext); }
            catch (CryptographicException) { return false; }
            if (!security.TryVerifyTotp(secret, code, out var acceptedStep,
                    enforceTotpReplayProtection ? user.MfaLastAcceptedStep : null)) return false;
            if (enforceTotpReplayProtection)
            {
                var updated = await db.Users.Where(item => item.Id == user.Id
                                                           && (item.MfaLastAcceptedStep == null || item.MfaLastAcceptedStep < acceptedStep))
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.MfaLastAcceptedStep, acceptedStep));
                if (updated != 1) return false;
                user.MfaLastAcceptedStep = acceptedStep;
            }
            return true;
        }

        var normalized = MfaSecurity.NormalizeRecoveryCode(code);
        if (normalized.Length != 10) return false;
        var hash = security.HashRecoveryCode(user.Id, normalized);
        var consumed = await db.MfaRecoveryCodes
            .Where(item => item.UserId == user.Id && item.CodeHash == hash && item.UsedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.UsedAt, security.UtcNow));
        return consumed == 1;
    }

    private static async Task RevokeOtherSessionsAndAudit(
        AppDbContext db,
        UserSession session,
        string action,
        DateTimeOffset now)
    {
        await db.Sessions.Where(item => item.UserId == session.UserId && item.Id != session.Id && item.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.RevokedAt, now));
        var organizationIds = await db.Memberships.Where(item => item.UserId == session.UserId)
            .Select(item => item.OrganizationId).ToListAsync();
        db.AuditEvents.AddRange(organizationIds.Select(organizationId => new AuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = session.UserId,
            Action = action,
            ResourceType = "user",
            ResourceId = session.UserId,
            DiffJson = "{}"
        }));
    }
}

public sealed record MfaPasswordRequest(string? CurrentPassword);
public sealed record MfaCodeRequest(string? Code);
public sealed record MfaChallengeRequest(string? ChallengeToken, string? Code);
public sealed record MfaProtectedActionRequest(string? CurrentPassword, string? Code);

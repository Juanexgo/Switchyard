using Microsoft.EntityFrameworkCore;

namespace Switchyard.Api;

public enum MembershipRole { Owner, Admin, Developer, Viewer }
public enum RecordStatus { Active, Archived }
public enum FlagType { Boolean, String, Number, Json }
public enum FlagStatus { Active, Inactive, Archived }
public enum RolloutMode { Immediate, Percentage, Scheduled, Gradual }
public enum RolloutStatus { Scheduled, Running, Completed, Cancelled, RolledBack, Failed }

public sealed class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Email { get; set; }
    public required string NormalizedEmail { get; set; }
    public required string DisplayName { get; set; }
    public required string PasswordHash { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset? EmailVerifiedAt { get; set; }
    public string? MfaSecretCiphertext { get; set; }
    public DateTimeOffset? MfaEnabledAt { get; set; }
    public long? MfaLastAcceptedStep { get; set; }
    public bool PasswordLoginDisabled { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<Membership> Memberships { get; set; } = [];
}

public sealed class Organization
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<Membership> Memberships { get; set; } = [];
}

public sealed class Membership
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public MembershipRole Role { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string TokenHash { get; set; }
    public string UserAgent { get; set; } = "Unknown client";
    public string IpAddressHash { get; set; } = "";
    public string AuthenticationMethod { get; set; } = "password";
    public Guid? OidcProviderId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class Invitation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public required string Email { get; set; }
    public required string NormalizedEmail { get; set; }
    public MembershipRole Role { get; set; }
    public required string TokenHash { get; set; }
    public Guid InvitedByUserId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PasswordReset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class EmailVerificationChallenge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string CodeHash { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset LastSentAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MfaEnrollment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string SecretCiphertext { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MfaLoginChallenge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string TokenHash { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MfaRecoveryCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string CodeHash { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class EnterpriseOidcProvider
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public required string DisplayName { get; set; }
    public required string Issuer { get; set; }
    public required string ClientId { get; set; }
    public required string ClientSecretCiphertext { get; set; }
    public string TokenEndpointAuthMethod { get; set; } = "client_secret_basic";
    public required string AllowedDomainsJson { get; set; }
    public string AccessMode { get; set; } = "optional";
    public bool AutoProvision { get; set; }
    public MembershipRole DefaultRole { get; set; } = MembershipRole.Viewer;
    public string RoleClaim { get; set; } = "groups";
    public string AdminClaimValuesJson { get; set; } = "[]";
    public string DeveloperClaimValuesJson { get; set; } = "[]";
    public string BreakGlassEmailsJson { get; set; } = "[]";
    public bool Enabled { get; set; } = true;
    public Guid CreatedByUserId { get; set; }
    public User CreatedByUser { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class OidcLoginState
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OidcProviderId { get; set; }
    public EnterpriseOidcProvider OidcProvider { get; set; } = null!;
    public required string StateHash { get; set; }
    public required string NonceHash { get; set; }
    public required string CodeVerifierCiphertext { get; set; }
    public required string RedirectUri { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class OidcIdentity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OidcProviderId { get; set; }
    public EnterpriseOidcProvider OidcProvider { get; set; } = null!;
    public required string Subject { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string Email { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastLoginAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class OrganizationSubscription
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public required string Plan { get; set; }
    public required string Status { get; set; }
    public required string Provider { get; set; }
    public string? ProviderCustomerId { get; set; }
    public string? ProviderSubscriptionId { get; set; }
    public DateTimeOffset? CurrentPeriodEnd { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class BillingWebhookEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Provider { get; set; }
    public required string EventId { get; set; }
    public required string EventType { get; set; }
    public DateTimeOffset ProcessedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class GitHubInstallation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public long InstallationId { get; set; }
    public long AccountId { get; set; }
    public required string AccountLogin { get; set; }
    public required string AccountType { get; set; }
    public required string RepositorySelection { get; set; }
    public required string Status { get; set; }
    public Guid InstalledByUserId { get; set; }
    public User InstalledByUser { get; set; } = null!;
    public DateTimeOffset? LastSyncedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<GitHubRepository> Repositories { get; set; } = [];
}

public sealed class GitHubRepository
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GitHubInstallationId { get; set; }
    public GitHubInstallation GitHubInstallation { get; set; } = null!;
    public long RepositoryId { get; set; }
    public required string OwnerLogin { get; set; }
    public required string Name { get; set; }
    public required string FullName { get; set; }
    public required string HtmlUrl { get; set; }
    public required string DefaultBranch { get; set; }
    public bool IsPrivate { get; set; }
    public bool IsArchived { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public DateTimeOffset? PushedAt { get; set; }
    public DateTimeOffset SyncedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class GitHubSetupState
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class GitHubWebhookDelivery
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public required string DeliveryId { get; set; }
    public required string Event { get; set; }
    public string? Action { get; set; }
    public long InstallationId { get; set; }
    public long? RepositoryId { get; set; }
    public DateTimeOffset ProcessedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Type { get; set; }
    public required string PayloadJson { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAt { get; set; }
}

public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public required string Name { get; set; }
    public required string Key { get; set; }
    public required string Description { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<ProjectEnvironment> Environments { get; set; } = [];
    public List<FeatureFlag> FeatureFlags { get; set; } = [];
}

public sealed class ProjectEnvironment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public required string Name { get; set; }
    public required string Key { get; set; }
    public int SortOrder { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class EnvironmentApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EnvironmentId { get; set; }
    public ProjectEnvironment Environment { get; set; } = null!;
    public required string Name { get; set; }
    public required string Prefix { get; set; }
    public required string SecretHash { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class FeatureFlag
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public required string Key { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public FlagType Type { get; set; }
    public required string DefaultValueJson { get; set; }
    public required string TagsJson { get; set; }
    public Guid? OwnerUserId { get; set; }
    public User? OwnerUser { get; set; }
    public FlagStatus Status { get; set; } = FlagStatus.Active;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<FlagEnvironmentState> EnvironmentStates { get; set; } = [];
    public List<FlagVersion> Versions { get; set; } = [];
}

public sealed class FlagEnvironmentState
{
    public Guid FeatureFlagId { get; set; }
    public FeatureFlag FeatureFlag { get; set; } = null!;
    public Guid EnvironmentId { get; set; }
    public ProjectEnvironment Environment { get; set; } = null!;
    public bool Enabled { get; set; }
    public required string ValueJson { get; set; }
    public string RulesJson { get; set; } = "[]";
    public int CurrentVersion { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class FlagVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FeatureFlagId { get; set; }
    public FeatureFlag FeatureFlag { get; set; } = null!;
    public Guid EnvironmentId { get; set; }
    public ProjectEnvironment Environment { get; set; } = null!;
    public int Version { get; set; }
    public bool Enabled { get; set; }
    public required string ValueJson { get; set; }
    public string RulesJson { get; set; } = "[]";
    public Guid ActorUserId { get; set; }
    public User ActorUser { get; set; } = null!;
    public string? Reason { get; set; }
    public required string DiffJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Rollout
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public Guid FeatureFlagId { get; set; }
    public FeatureFlag FeatureFlag { get; set; } = null!;
    public Guid EnvironmentId { get; set; }
    public ProjectEnvironment Environment { get; set; } = null!;
    public Guid ActorUserId { get; set; }
    public User ActorUser { get; set; } = null!;
    public RolloutMode Mode { get; set; }
    public RolloutStatus Status { get; set; } = RolloutStatus.Scheduled;
    public int StartingVersion { get; set; }
    public long Revision { get; set; } = 1;
    public bool TargetEnabled { get; set; }
    public required string TargetValueJson { get; set; }
    public required string BaseRulesJson { get; set; }
    public decimal CurrentPercentage { get; set; }
    public decimal TargetPercentage { get; set; }
    public decimal StepPercentage { get; set; }
    public int? StepIntervalSeconds { get; set; }
    public DateTimeOffset StartAtUtc { get; set; }
    public DateTimeOffset? NextStepAtUtc { get; set; }
    public string? Reason { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
}

public sealed class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;
    public Guid ActorUserId { get; set; }
    public User ActorUser { get; set; } = null!;
    public required string Action { get; set; }
    public required string ResourceType { get; set; }
    public Guid ResourceId { get; set; }
    public Guid? EnvironmentId { get; set; }
    public required string DiffJson { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class EvaluationEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid EnvironmentId { get; set; }
    public Guid FeatureFlagId { get; set; }
    public required string FlagKey { get; set; }
    public int Version { get; set; }
    public required string Variant { get; set; }
    public required string Reason { get; set; }
    public double DurationMs { get; set; }
    public bool Error { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<PasswordReset> PasswordResets => Set<PasswordReset>();
    public DbSet<EmailVerificationChallenge> EmailVerificationChallenges => Set<EmailVerificationChallenge>();
    public DbSet<MfaEnrollment> MfaEnrollments => Set<MfaEnrollment>();
    public DbSet<MfaLoginChallenge> MfaLoginChallenges => Set<MfaLoginChallenge>();
    public DbSet<MfaRecoveryCode> MfaRecoveryCodes => Set<MfaRecoveryCode>();
    public DbSet<EnterpriseOidcProvider> EnterpriseOidcProviders => Set<EnterpriseOidcProvider>();
    public DbSet<OidcLoginState> OidcLoginStates => Set<OidcLoginState>();
    public DbSet<OidcIdentity> OidcIdentities => Set<OidcIdentity>();
    public DbSet<OrganizationSubscription> OrganizationSubscriptions => Set<OrganizationSubscription>();
    public DbSet<BillingWebhookEvent> BillingWebhookEvents => Set<BillingWebhookEvent>();
    public DbSet<GitHubInstallation> GitHubInstallations => Set<GitHubInstallation>();
    public DbSet<GitHubRepository> GitHubRepositories => Set<GitHubRepository>();
    public DbSet<GitHubSetupState> GitHubSetupStates => Set<GitHubSetupState>();
    public DbSet<GitHubWebhookDelivery> GitHubWebhookDeliveries => Set<GitHubWebhookDelivery>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectEnvironment> ProjectEnvironments => Set<ProjectEnvironment>();
    public DbSet<EnvironmentApiKey> ApiKeys => Set<EnvironmentApiKey>();
    public DbSet<FeatureFlag> FeatureFlags => Set<FeatureFlag>();
    public DbSet<FlagEnvironmentState> FlagEnvironmentStates => Set<FlagEnvironmentState>();
    public DbSet<FlagVersion> FlagVersions => Set<FlagVersion>();
    public DbSet<Rollout> Rollouts => Set<Rollout>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<EvaluationEvent> EvaluationEvents => Set<EvaluationEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("citext");
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasIndex(x => x.NormalizedEmail).IsUnique();
            entity.Property(x => x.Email).HasMaxLength(320);
            entity.Property(x => x.NormalizedEmail).HasMaxLength(320);
            entity.Property(x => x.DisplayName).HasMaxLength(120);
            entity.Property(x => x.PasswordHash).HasMaxLength(1024);
            entity.Property(x => x.MfaSecretCiphertext).HasMaxLength(2048);
        });
        modelBuilder.Entity<Organization>(entity =>
        {
            entity.HasIndex(x => x.Slug).IsUnique();
            entity.Property(x => x.Name).HasMaxLength(120);
            entity.Property(x => x.Slug).HasMaxLength(80);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });
        modelBuilder.Entity<Membership>(entity =>
        {
            entity.HasKey(x => new { x.OrganizationId, x.UserId });
            entity.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            entity.HasOne(x => x.Organization).WithMany(x => x.Memberships).HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.User).WithMany(x => x.Memberships).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<UserSession>(entity =>
        {
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => x.ExpiresAt);
            entity.Property(x => x.TokenHash).HasMaxLength(64);
            entity.Property(x => x.UserAgent).HasMaxLength(256);
            entity.Property(x => x.IpAddressHash).HasMaxLength(64);
            entity.Property(x => x.AuthenticationMethod).HasMaxLength(20);
        });
        modelBuilder.Entity<Invitation>(entity =>
        {
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.OrganizationId, x.NormalizedEmail });
            entity.Property(x => x.Email).HasMaxLength(320);
            entity.Property(x => x.NormalizedEmail).HasMaxLength(320);
            entity.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.TokenHash).HasMaxLength(64);
        });
        modelBuilder.Entity<PasswordReset>(entity =>
        {
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.Property(x => x.TokenHash).HasMaxLength(64);
        });
        modelBuilder.Entity<EmailVerificationChallenge>(entity =>
        {
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasIndex(x => x.ExpiresAt);
            entity.Property(x => x.CodeHash).HasMaxLength(64);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<MfaEnrollment>(entity =>
        {
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasIndex(x => x.ExpiresAt);
            entity.Property(x => x.SecretCiphertext).HasMaxLength(2048);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<MfaLoginChallenge>(entity =>
        {
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.ExpiresAt });
            entity.Property(x => x.TokenHash).HasMaxLength(64);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<MfaRecoveryCode>(entity =>
        {
            entity.HasIndex(x => new { x.UserId, x.CodeHash }).IsUnique();
            entity.Property(x => x.CodeHash).HasMaxLength(64);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<EnterpriseOidcProvider>(entity =>
        {
            entity.HasIndex(x => x.OrganizationId).IsUnique();
            entity.HasIndex(x => x.Issuer);
            entity.Property(x => x.DisplayName).HasMaxLength(80);
            entity.Property(x => x.Issuer).HasMaxLength(500);
            entity.Property(x => x.ClientId).HasMaxLength(300);
            entity.Property(x => x.ClientSecretCiphertext).HasMaxLength(2048);
            entity.Property(x => x.TokenEndpointAuthMethod).HasMaxLength(40);
            entity.Property(x => x.AllowedDomainsJson).HasMaxLength(2000);
            entity.Property(x => x.AccessMode).HasMaxLength(20);
            entity.Property(x => x.DefaultRole).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.RoleClaim).HasMaxLength(100);
            entity.Property(x => x.AdminClaimValuesJson).HasMaxLength(4000);
            entity.Property(x => x.DeveloperClaimValuesJson).HasMaxLength(4000);
            entity.Property(x => x.BreakGlassEmailsJson).HasMaxLength(4000);
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.CreatedByUser).WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<OidcLoginState>(entity =>
        {
            entity.HasIndex(x => x.StateHash).IsUnique();
            entity.HasIndex(x => new { x.OidcProviderId, x.ExpiresAt });
            entity.Property(x => x.StateHash).HasMaxLength(64);
            entity.Property(x => x.NonceHash).HasMaxLength(64);
            entity.Property(x => x.CodeVerifierCiphertext).HasMaxLength(2048);
            entity.Property(x => x.RedirectUri).HasMaxLength(1000);
            entity.HasOne(x => x.OidcProvider).WithMany().HasForeignKey(x => x.OidcProviderId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OidcIdentity>(entity =>
        {
            entity.HasIndex(x => new { x.OidcProviderId, x.Subject }).IsUnique();
            entity.HasIndex(x => new { x.OidcProviderId, x.UserId }).IsUnique();
            entity.Property(x => x.Subject).HasMaxLength(500);
            entity.Property(x => x.Email).HasMaxLength(320);
            entity.HasOne(x => x.OidcProvider).WithMany().HasForeignKey(x => x.OidcProviderId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OrganizationSubscription>(entity =>
        {
            entity.HasIndex(x => x.OrganizationId).IsUnique();
            entity.HasIndex(x => x.ProviderSubscriptionId).IsUnique();
            entity.Property(x => x.Plan).HasMaxLength(40);
            entity.Property(x => x.Status).HasMaxLength(40);
            entity.Property(x => x.Provider).HasMaxLength(40);
            entity.Property(x => x.ProviderCustomerId).HasMaxLength(160);
            entity.Property(x => x.ProviderSubscriptionId).HasMaxLength(160);
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<BillingWebhookEvent>(entity =>
        {
            entity.HasIndex(x => new { x.Provider, x.EventId }).IsUnique();
            entity.Property(x => x.Provider).HasMaxLength(40);
            entity.Property(x => x.EventId).HasMaxLength(160);
            entity.Property(x => x.EventType).HasMaxLength(120);
        });
        modelBuilder.Entity<GitHubInstallation>(entity =>
        {
            entity.HasIndex(x => x.InstallationId).IsUnique();
            entity.HasIndex(x => new { x.OrganizationId, x.AccountLogin });
            entity.Property(x => x.AccountLogin).HasMaxLength(100);
            entity.Property(x => x.AccountType).HasMaxLength(40);
            entity.Property(x => x.RepositorySelection).HasMaxLength(20);
            entity.Property(x => x.Status).HasMaxLength(20);
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.InstalledByUser).WithMany().HasForeignKey(x => x.InstalledByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<GitHubRepository>(entity =>
        {
            entity.HasIndex(x => x.RepositoryId).IsUnique();
            entity.HasIndex(x => new { x.GitHubInstallationId, x.FullName }).IsUnique();
            entity.HasIndex(x => x.ProjectId);
            entity.Property(x => x.OwnerLogin).HasMaxLength(100);
            entity.Property(x => x.Name).HasMaxLength(100);
            entity.Property(x => x.FullName).HasMaxLength(201);
            entity.Property(x => x.HtmlUrl).HasMaxLength(500);
            entity.Property(x => x.DefaultBranch).HasMaxLength(255);
            entity.HasOne(x => x.GitHubInstallation).WithMany(x => x.Repositories).HasForeignKey(x => x.GitHubInstallationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<GitHubSetupState>(entity =>
        {
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.OrganizationId, x.UserId, x.ExpiresAt });
            entity.Property(x => x.TokenHash).HasMaxLength(64);
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<GitHubWebhookDelivery>(entity =>
        {
            entity.HasIndex(x => x.DeliveryId).IsUnique();
            entity.HasIndex(x => new { x.OrganizationId, x.ProcessedAt });
            entity.Property(x => x.DeliveryId).HasMaxLength(100);
            entity.Property(x => x.Event).HasMaxLength(100);
            entity.Property(x => x.Action).HasMaxLength(100);
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OutboxMessage>(entity => entity.HasIndex(x => new { x.ProcessedAt, x.OccurredAt }));
        modelBuilder.Entity<Project>(entity =>
        {
            entity.HasIndex(x => new { x.OrganizationId, x.Key }).IsUnique();
            entity.Property(x => x.Name).HasMaxLength(120);
            entity.Property(x => x.Key).HasMaxLength(80);
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProjectEnvironment>(entity =>
        {
            entity.HasIndex(x => new { x.ProjectId, x.Key }).IsUnique();
            entity.Property(x => x.Name).HasMaxLength(80);
            entity.Property(x => x.Key).HasMaxLength(40);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasOne(x => x.Project).WithMany(x => x.Environments).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<EnvironmentApiKey>(entity =>
        {
            entity.HasIndex(x => new { x.EnvironmentId, x.Prefix }).IsUnique();
            entity.Property(x => x.Name).HasMaxLength(120);
            entity.Property(x => x.Prefix).HasMaxLength(24);
            entity.Property(x => x.SecretHash).HasMaxLength(64);
            entity.HasOne(x => x.Environment).WithMany().HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FeatureFlag>(entity =>
        {
            entity.HasIndex(x => new { x.ProjectId, x.Key }).IsUnique();
            entity.Property(x => x.Key).HasMaxLength(120);
            entity.Property(x => x.Name).HasMaxLength(160);
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasOne(x => x.Project).WithMany(x => x.FeatureFlags).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.OwnerUser).WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<FlagEnvironmentState>(entity =>
        {
            entity.HasKey(x => new { x.FeatureFlagId, x.EnvironmentId });
            entity.HasOne(x => x.FeatureFlag).WithMany(x => x.EnvironmentStates).HasForeignKey(x => x.FeatureFlagId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Environment).WithMany().HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FlagVersion>(entity =>
        {
            entity.HasIndex(x => new { x.FeatureFlagId, x.EnvironmentId, x.Version }).IsUnique();
            entity.Property(x => x.Reason).HasMaxLength(500);
            entity.HasOne(x => x.FeatureFlag).WithMany(x => x.Versions).HasForeignKey(x => x.FeatureFlagId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Environment).WithMany().HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.ActorUser).WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Rollout>(entity =>
        {
            entity.HasIndex(x => new { x.Status, x.NextStepAtUtc });
            entity.HasIndex(x => new { x.FeatureFlagId, x.EnvironmentId, x.CreatedAt });
            entity.HasIndex(x => new { x.FeatureFlagId, x.EnvironmentId }).HasFilter("\"Status\" IN ('Scheduled', 'Running')").IsUnique();
            entity.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.CurrentPercentage).HasPrecision(5, 2);
            entity.Property(x => x.TargetPercentage).HasPrecision(5, 2);
            entity.Property(x => x.StepPercentage).HasPrecision(5, 2);
            entity.Property(x => x.Reason).HasMaxLength(500);
            entity.Property(x => x.LastError).HasMaxLength(2000);
            entity.Property(x => x.Revision).IsConcurrencyToken();
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.FeatureFlag).WithMany().HasForeignKey(x => x.FeatureFlagId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Environment).WithMany().HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.ActorUser).WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<AuditEvent>(entity =>
        {
            entity.HasIndex(x => new { x.OrganizationId, x.OccurredAt });
            entity.Property(x => x.Action).HasMaxLength(80);
            entity.Property(x => x.ResourceType).HasMaxLength(80);
            entity.Property(x => x.Reason).HasMaxLength(500);
            entity.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.ActorUser).WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<EvaluationEvent>(entity =>
        {
            entity.HasIndex(x => new { x.OrganizationId, x.EnvironmentId, x.FeatureFlagId, x.OccurredAt });
            entity.Property(x => x.FlagKey).HasMaxLength(120);
            entity.Property(x => x.Variant).HasMaxLength(80);
            entity.Property(x => x.Reason).HasMaxLength(40);
        });
    }
}

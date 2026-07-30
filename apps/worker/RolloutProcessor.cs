using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using Npgsql;

namespace Switchyard.Worker;

public sealed class RolloutProcessor(NpgsqlDataSource dataSource, TimeProvider clock, ILogger<RolloutProcessor> logger)
{
    public async Task<bool> ProcessOne(CancellationToken cancellationToken = default)
    {
        using var activity = WorkerTelemetry.ActivitySource.StartActivity("rollout.process", ActivityKind.Consumer);
        var now = clock.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var rollout = await Claim(connection, transaction, now, cancellationToken);
        if (rollout is null) { await transaction.RollbackAsync(cancellationToken); return false; }
        var state = await LoadState(connection, transaction, rollout, cancellationToken);
        if (state is null) { await Fail(connection, transaction, rollout, now, "Flag environment state no longer exists.", cancellationToken); await transaction.CommitAsync(cancellationToken); return true; }

        var percentage = rollout.Mode == "Gradual" ? Math.Min(rollout.CurrentPercentage + rollout.StepPercentage, rollout.TargetPercentage) : rollout.TargetPercentage;
        var complete = rollout.Mode != "Gradual" || percentage >= rollout.TargetPercentage;
        var direct = rollout.Mode is "Immediate" or "Scheduled" || (rollout.Mode == "Gradual" && percentage >= 100);
        var enabled = direct ? rollout.TargetEnabled : true;
        var valueJson = direct ? rollout.TargetValueJson : state.ValueJson;
        var rulesJson = direct ? rollout.BaseRulesJson : PercentageRules(rollout, percentage);
        var nextVersion = state.Version + 1;
        var diff = JsonSerializer.Serialize(new { rolloutId = rollout.Id, rolloutMode = rollout.Mode.ToLowerInvariant(), percentage, before = new { state.Enabled, value = JsonNode.Parse(state.ValueJson), rules = JsonNode.Parse(state.RulesJson), version = state.Version }, after = new { enabled, value = JsonNode.Parse(valueJson), rules = JsonNode.Parse(rulesJson), version = nextVersion } });

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE "FlagEnvironmentStates" SET "Enabled"=@enabled, "ValueJson"=@value, "RulesJson"=@rules, "CurrentVersion"=@version, "UpdatedAt"=@now
                WHERE "FeatureFlagId"=@flag AND "EnvironmentId"=@environment;
                UPDATE "FeatureFlags" SET "UpdatedAt"=@now WHERE "Id"=@flag;
                INSERT INTO "FlagVersions" ("Id","FeatureFlagId","EnvironmentId","Version","Enabled","ValueJson","RulesJson","ActorUserId","Reason","DiffJson","CreatedAt")
                VALUES (@versionId,@flag,@environment,@version,@enabled,@value,@rules,@actor,@reason,@diff,@now);
                INSERT INTO "AuditEvents" ("Id","OrganizationId","ActorUserId","Action","ResourceType","ResourceId","EnvironmentId","DiffJson","Reason","OccurredAt")
                VALUES (@auditId,@organization,@actor,'rollout.step.applied','rollout',@rollout,@environment,@diff,@reason,@now);
                INSERT INTO "OutboxMessages" ("Id","Type","PayloadJson","OccurredAt","ProcessedAt")
                VALUES (@outboxId,'flag.configuration.updated',@payload,@now,NULL);
                """;
            command.Parameters.AddWithValue("enabled", enabled); command.Parameters.AddWithValue("value", valueJson); command.Parameters.AddWithValue("rules", rulesJson); command.Parameters.AddWithValue("version", nextVersion); command.Parameters.AddWithValue("now", now);
            command.Parameters.AddWithValue("flag", rollout.FeatureFlagId); command.Parameters.AddWithValue("environment", rollout.EnvironmentId); command.Parameters.AddWithValue("versionId", Guid.NewGuid()); command.Parameters.AddWithValue("actor", rollout.ActorUserId);
            command.Parameters.AddWithValue("reason", (object?)rollout.Reason ?? DBNull.Value); command.Parameters.AddWithValue("diff", diff); command.Parameters.AddWithValue("auditId", Guid.NewGuid()); command.Parameters.AddWithValue("organization", rollout.OrganizationId); command.Parameters.AddWithValue("rollout", rollout.Id); command.Parameters.AddWithValue("outboxId", Guid.NewGuid());
            command.Parameters.AddWithValue("payload", JsonSerializer.Serialize(new { flagId = rollout.FeatureFlagId, environmentId = rollout.EnvironmentId, version = nextVersion, rolloutId = rollout.Id, changedAt = now }));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = complete
                ? "UPDATE \"Rollouts\" SET \"Status\"='Completed', \"CurrentPercentage\"=@percentage, \"NextStepAtUtc\"=NULL, \"CompletedAt\"=@now, \"UpdatedAt\"=@now, \"Revision\"=\"Revision\"+1, \"LastError\"=NULL WHERE \"Id\"=@id AND \"Revision\"=@revision"
                : "UPDATE \"Rollouts\" SET \"Status\"='Running', \"CurrentPercentage\"=@percentage, \"NextStepAtUtc\"=@next, \"UpdatedAt\"=@now, \"Revision\"=\"Revision\"+1, \"LastError\"=NULL WHERE \"Id\"=@id AND \"Revision\"=@revision";
            command.Parameters.AddWithValue("percentage", percentage); command.Parameters.AddWithValue("now", now); command.Parameters.AddWithValue("id", rollout.Id); command.Parameters.AddWithValue("revision", rollout.Revision);
            if (!complete) command.Parameters.AddWithValue("next", now.AddSeconds(rollout.StepIntervalSeconds!.Value));
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Rollout revision changed while its row was locked.");
        }
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Applied rollout {RolloutId} at {Percentage}% as flag version {Version}.", rollout.Id, percentage, nextVersion);
        activity?.SetTag("switchyard.rollout.id", rollout.Id); activity?.SetTag("switchyard.environment.id", rollout.EnvironmentId); activity?.SetTag("switchyard.version", nextVersion);
        WorkerTelemetry.RolloutSteps.Add(1);
        return true;
    }

    private static async Task<RolloutRow?> Claim(NpgsqlConnection connection, NpgsqlTransaction transaction, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = """
            SELECT "Id","OrganizationId","FeatureFlagId","EnvironmentId","ActorUserId","Mode","Revision","TargetEnabled","TargetValueJson","BaseRulesJson","CurrentPercentage","TargetPercentage","StepPercentage","StepIntervalSeconds","Reason"
            FROM "Rollouts" WHERE "Status" IN ('Scheduled','Running') AND "NextStepAtUtc" <= @now
            ORDER BY "NextStepAtUtc", "CreatedAt" LIMIT 1 FOR UPDATE SKIP LOCKED
            """;
        command.Parameters.AddWithValue("now", now);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new RolloutRow(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetGuid(4), reader.GetString(5), reader.GetInt64(6), reader.GetBoolean(7), reader.GetString(8), reader.GetString(9), reader.GetDecimal(10), reader.GetDecimal(11), reader.GetDecimal(12), reader.IsDBNull(13) ? null : reader.GetInt32(13), reader.IsDBNull(14) ? null : reader.GetString(14));
    }

    private static async Task<StateRow?> LoadState(NpgsqlConnection connection, NpgsqlTransaction transaction, RolloutRow rollout, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT \"Enabled\",\"ValueJson\",\"RulesJson\",\"CurrentVersion\" FROM \"FlagEnvironmentStates\" WHERE \"FeatureFlagId\"=@flag AND \"EnvironmentId\"=@environment FOR UPDATE";
        command.Parameters.AddWithValue("flag", rollout.FeatureFlagId); command.Parameters.AddWithValue("environment", rollout.EnvironmentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new StateRow(reader.GetBoolean(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3)) : null;
    }

    private static string PercentageRules(RolloutRow rollout, decimal percentage)
    {
        var rules = JsonNode.Parse(rollout.BaseRulesJson)?.AsArray() ?? [];
        rules.Insert(0, new JsonObject { ["priority"] = 0, ["name"] = $"Rollout {rollout.Id:N}", ["match"] = "all", ["conditions"] = new JsonArray(new JsonObject { ["attribute"] = "targetingKey", ["operator"] = "exists", ["value"] = true }), ["value"] = JsonNode.Parse(rollout.TargetValueJson), ["variant"] = $"rollout-{percentage:0.##}", ["percentage"] = percentage });
        return rules.ToJsonString();
    }

    private static async Task Fail(NpgsqlConnection connection, NpgsqlTransaction transaction, RolloutRow rollout, DateTimeOffset now, string error, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "UPDATE \"Rollouts\" SET \"Status\"='Failed',\"LastError\"=@error,\"NextStepAtUtc\"=NULL,\"UpdatedAt\"=@now,\"Revision\"=\"Revision\"+1 WHERE \"Id\"=@id AND \"Revision\"=@revision";
        command.Parameters.AddWithValue("error", error); command.Parameters.AddWithValue("now", now); command.Parameters.AddWithValue("id", rollout.Id); command.Parameters.AddWithValue("revision", rollout.Revision); await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed record RolloutRow(Guid Id, Guid OrganizationId, Guid FeatureFlagId, Guid EnvironmentId, Guid ActorUserId, string Mode, long Revision, bool TargetEnabled, string TargetValueJson, string BaseRulesJson, decimal CurrentPercentage, decimal TargetPercentage, decimal StepPercentage, int? StepIntervalSeconds, string? Reason);
    private sealed record StateRow(bool Enabled, string ValueJson, string RulesJson, int Version);
}

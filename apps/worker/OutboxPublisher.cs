using System.Text.Json;
using System.Diagnostics;
using Npgsql;
using StackExchange.Redis;

namespace Switchyard.Worker;

public interface IConfigurationPublisher { Task Publish(Guid environmentId, DateTimeOffset occurredAt); }

public sealed class RedisConfigurationPublisher(IConfiguration configuration) : IConfigurationPublisher, IAsyncDisposable
{
    private readonly string _endpoint = configuration["REDIS_URL"] ?? throw new InvalidOperationException("REDIS_URL is required.");
    private ConnectionMultiplexer? _connection;
    public async Task Publish(Guid environmentId, DateTimeOffset occurredAt)
    {
        _connection ??= await ConnectionMultiplexer.ConnectAsync(_endpoint);
        await _connection.GetSubscriber().PublishAsync(RedisChannel.Literal("switchyard:configuration:v1"), JsonSerializer.Serialize(new { environmentId, occurredAt }));
    }
    public async ValueTask DisposeAsync() { if (_connection is not null) await _connection.DisposeAsync(); }
}

public sealed class OutboxPublisher(NpgsqlDataSource dataSource, IConfigurationPublisher publisher, TimeProvider clock, ILogger<OutboxPublisher> logger)
{
    public async Task<bool> PublishOne(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var select = connection.CreateCommand(); select.Transaction = transaction;
        select.CommandText = "SELECT \"Id\",\"PayloadJson\",\"OccurredAt\" FROM \"OutboxMessages\" WHERE \"ProcessedAt\" IS NULL AND \"Type\"='flag.configuration.updated' ORDER BY \"OccurredAt\" LIMIT 1 FOR UPDATE SKIP LOCKED";
        Guid id; string payload; DateTimeOffset occurredAt;
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken)) return false;
            id = reader.GetGuid(0); payload = reader.GetString(1); occurredAt = reader.GetFieldValue<DateTimeOffset>(2);
        }
        using var document = JsonDocument.Parse(payload);
        if (!TryEnvironment(document.RootElement, out var environmentId)) throw new InvalidOperationException($"Configuration outbox message {id} has no environmentId.");
        var traceParent = document.RootElement.TryGetProperty("traceparent", out var trace) ? trace.GetString() : null;
        ActivityContext.TryParse(traceParent, null, out var parentContext);
        using var activity = WorkerTelemetry.ActivitySource.StartActivity("configuration.publish", ActivityKind.Consumer, parentContext);
        await publisher.Publish(environmentId, occurredAt);
        await using var update = connection.CreateCommand(); update.Transaction = transaction;
        update.CommandText = "UPDATE \"OutboxMessages\" SET \"ProcessedAt\"=@now WHERE \"Id\"=@id AND \"ProcessedAt\" IS NULL";
        update.Parameters.AddWithValue("now", clock.GetUtcNow()); update.Parameters.AddWithValue("id", id);
        if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Outbox message was processed concurrently.");
        await transaction.CommitAsync(cancellationToken); WorkerTelemetry.PublishedConfigurations.Add(1); activity?.SetTag("switchyard.environment.id", environmentId); logger.LogDebug("Published configuration outbox message {MessageId} for {EnvironmentId}.", id, environmentId); return true;
    }
    private static bool TryEnvironment(JsonElement payload, out Guid environmentId)
    {
        foreach (var property in payload.EnumerateObject()) if (property.Name.Equals("environmentId", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String && property.Value.TryGetGuid(out environmentId)) return true;
        environmentId = default; return false;
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System.Text.Json;

namespace Switchyard.Api;

public sealed class RedisConfigurationSubscriber(
    IConfiguration configuration,
    IFlagConfigurationCache flagCache,
    ISdkKeyAuthenticationCache keyCache,
    IConfigurationChangeHub changes,
    ILogger<RedisConfigurationSubscriber> logger) : BackgroundService
{
    public const string ChannelName = "switchyard:configuration:v1";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var endpoint = configuration["REDIS_URL"];
        if (string.IsNullOrWhiteSpace(endpoint)) { logger.LogInformation("Redis configuration propagation is disabled because REDIS_URL is not configured."); return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await ConnectionMultiplexer.ConnectAsync(endpoint);
                var subscriber = connection.GetSubscriber();
                await subscriber.SubscribeAsync(RedisChannel.Literal(ChannelName), (_, message) =>
                {
                    if (!TryMessage(message.ToString(), out var environmentId, out var occurredAt)) return;
                    flagCache.Invalidate(environmentId);
                    keyCache.InvalidateEnvironment(environmentId);
                    changes.Publish(environmentId);
                    if (occurredAt is not null) SwitchyardTelemetry.Propagation(DateTimeOffset.UtcNow - occurredAt.Value);
                });
                logger.LogInformation("Subscribed to Redis configuration propagation.");
                await connection.GetDatabase().PingAsync();
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Redis configuration subscriber disconnected; retrying.");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private static bool TryMessage(string value, out Guid environmentId, out DateTimeOffset? occurredAt)
    {
        if (Guid.TryParse(value, out environmentId)) { occurredAt = null; return true; }
        try
        {
            using var document = JsonDocument.Parse(value); var root = document.RootElement;
            environmentId = root.GetProperty("environmentId").GetGuid();
            occurredAt = root.TryGetProperty("occurredAt", out var timestamp) ? timestamp.GetDateTimeOffset() : null;
            return true;
        }
        catch (Exception) { environmentId = default; occurredAt = null; return false; }
    }
}

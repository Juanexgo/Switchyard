namespace Switchyard.Worker;

public sealed class Worker(RolloutProcessor rollouts, OutboxPublisher outbox, IConfiguration configuration, ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Clamp(configuration.GetValue("WORKER_POLL_INTERVAL_MS", 500), 100, 30_000));
        logger.LogInformation("Switchyard durable rollout worker started with {Interval} ms polling.", interval.TotalMilliseconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var changed = await rollouts.ProcessOne(stoppingToken);
                var published = await outbox.PublishOne(stoppingToken);
                if (!changed && !published) await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                WorkerTelemetry.WorkerErrors.Add(1);
                logger.LogError(exception, "Worker cycle failed; durable rows remain eligible for retry.");
                await Task.Delay(interval, stoppingToken);
            }
        }
    }
}

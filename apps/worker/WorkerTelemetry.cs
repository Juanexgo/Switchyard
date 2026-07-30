using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Switchyard.Worker;

public static class WorkerTelemetry
{
    public const string SourceName = "Switchyard.Worker";
    public static readonly ActivitySource ActivitySource = new(SourceName);
    public static readonly Meter Meter = new(SourceName);
    public static readonly Counter<long> RolloutSteps = Meter.CreateCounter<long>("switchyard.rollout.steps");
    public static readonly Counter<long> PublishedConfigurations = Meter.CreateCounter<long>("switchyard.configuration.published");
    public static readonly Counter<long> WorkerErrors = Meter.CreateCounter<long>("switchyard.worker.errors");
}

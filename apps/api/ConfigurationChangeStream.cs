using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace Switchyard.Api;

public sealed record ConfigurationChange(Guid EnvironmentId, DateTimeOffset ChangedAt);

public interface IConfigurationChangeHub
{
    ConfigurationSubscription Subscribe(Guid environmentId);
    void Publish(Guid environmentId);
}

public sealed class ConfigurationChangeHub : IConfigurationChangeHub
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Channel<ConfigurationChange>>> _subscriptions = new();

    public ConfigurationSubscription Subscribe(Guid environmentId)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<ConfigurationChange>(new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });
        _subscriptions.GetOrAdd(environmentId, _ => new())[id] = channel;
        return new ConfigurationSubscription(channel.Reader, () =>
        {
            if (_subscriptions.TryGetValue(environmentId, out var subscriptions))
            {
                subscriptions.TryRemove(id, out _);
                if (subscriptions.IsEmpty) _subscriptions.TryRemove(environmentId, out _);
            }
        });
    }

    public void Publish(Guid environmentId)
    {
        if (!_subscriptions.TryGetValue(environmentId, out var subscriptions)) return;
        var change = new ConfigurationChange(environmentId, DateTimeOffset.UtcNow);
        foreach (var channel in subscriptions.Values) channel.Writer.TryWrite(change);
    }
}

public sealed class ConfigurationSubscription(ChannelReader<ConfigurationChange> reader, Action dispose) : IAsyncDisposable
{
    public ChannelReader<ConfigurationChange> Reader { get; } = reader;
    public ValueTask DisposeAsync() { dispose(); return ValueTask.CompletedTask; }
}

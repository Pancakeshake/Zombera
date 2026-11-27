using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace ZomberaOrchHub.Hub;

public sealed record HubEventMessage(string EventName, object Payload, string Utc);

public sealed class HubEventBroadcaster
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ConcurrentDictionary<Guid, Channel<HubEventMessage>> _subscribers = new();
    private long _sequence;

    public int SubscriberCount => _subscribers.Count;
    public long Sequence => Interlocked.Read(ref _sequence);

    public (Guid Id, ChannelReader<HubEventMessage> Reader) Subscribe()
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<HubEventMessage>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _subscribers[id] = channel;
        return (id, channel.Reader);
    }

    public void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var ch))
        {
            ch.Writer.TryComplete();
        }
    }

    public void Publish(string eventName, object payload)
    {
        Interlocked.Increment(ref _sequence);
        var msg = new HubEventMessage(eventName, payload, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"));
        foreach (var kvp in _subscribers)
        {
            kvp.Value.Writer.TryWrite(msg);
        }
    }

    public static string FormatSseFrame(HubEventMessage msg, long id)
    {
        var json = JsonSerializer.Serialize(new { type = msg.EventName, utc = msg.Utc, data = msg.Payload }, JsonOpts);
        return $"id: {id}\nevent: {msg.EventName}\ndata: {json}\n\n";
    }
}

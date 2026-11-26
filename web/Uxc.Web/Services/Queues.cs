using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace Uxc.Web.Services;

/// <summary>
/// Jobs waiting for a converter. Bounded: conversions are slow and memory-hungry, so when the queue is full new uploads
/// are turned away (with a message) instead of piling up.
/// </summary>
public sealed class ConversionQueue(IOptions<ConversionOptions> options)
{
    private readonly Channel<string> _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(Math.Max(1, options.Value.MaxQueueLength))
    {
        FullMode = BoundedChannelFullMode.Wait,
    });

    /// <summary>Queues <paramref name="jobId"/>; false when the queue is full.</summary>
    public bool TryEnqueue(string jobId) => _channel.Writer.TryWrite(jobId);

    /// <summary>Queues <paramref name="jobId"/>, waiting for room (used when recovering jobs after a restart).</summary>
    public ValueTask EnqueueAsync(string jobId, CancellationToken cancellation) => _channel.Writer.WriteAsync(jobId, cancellation);

    /// <summary>The waiting jobs, as they arrive.</summary>
    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellation) => _channel.Reader.ReadAllAsync(cancellation);

    /// <summary>How many jobs are waiting.</summary>
    public int Count => _channel.Reader.Count;
}

/// <summary>Paid jobs waiting to be emailed.</summary>
public sealed class DeliveryQueue
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>();

    /// <summary>Queues <paramref name="jobId"/> for delivery.</summary>
    public void Enqueue(string jobId) => _channel.Writer.TryWrite(jobId);

    /// <summary>The waiting jobs, as they arrive.</summary>
    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellation) => _channel.Reader.ReadAllAsync(cancellation);
}

using System.Threading.Channels;

namespace IfcDelta.Api.Processing;

/// <summary>A unit of background work.</summary>
public abstract record Job;

/// <summary>Parse an uploaded IFC file into element rows.</summary>
public sealed record ParseVersionJob(Guid VersionId) : Job;

/// <summary>Compare two parsed versions and store the changes.</summary>
public sealed record RunDiffJob(Guid DiffRunId) : Job;

/// <summary>
/// In-process job queue: an unbounded <see cref="Channel{T}"/> read by <see cref="ProcessingWorker"/>.
/// Enough for a single-instance demo; job state lives in the database, so nothing is lost on restart
/// (the worker re-queues unfinished work at start-up).
/// </summary>
public sealed class JobQueue
{
    private readonly Channel<Job> _channel = Channel.CreateUnbounded<Job>(
        new UnboundedChannelOptions { SingleReader = true });

    public ValueTask EnqueueAsync(Job job, CancellationToken ct = default) => _channel.Writer.WriteAsync(job, ct);

    public IAsyncEnumerable<Job> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

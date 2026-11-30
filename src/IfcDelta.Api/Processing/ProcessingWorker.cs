using IfcDelta.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace IfcDelta.Api.Processing;

/// <summary>
/// Single consumer of <see cref="JobQueue"/>. Runs one job at a time in its own DI scope,
/// and on start-up re-queues work left unfinished by a previous run of the app.
/// </summary>
public sealed class ProcessingWorker(JobQueue queue, IServiceScopeFactory scopes, ILogger<ProcessingWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RequeueUnfinishedAsync(stoppingToken);

            await foreach (var job in queue.ReadAllAsync(stoppingToken))
            {
                await RunJobAsync(job, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown. Letting this escape would count as a crashed service and stop the host.
        }
    }

    private async Task RunJobAsync(Job job, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            var task = job switch
            {
                ParseVersionJob p => sp.GetRequiredService<VersionParser>().RunAsync(p.VersionId, stoppingToken),
                RunDiffJob d => sp.GetRequiredService<DiffRunner>().RunAsync(d.DiffRunId, stoppingToken),
                _ => throw new NotSupportedException($"Unknown job {job.GetType().Name}"),
            };
            await task;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            // Handlers record their own failures; this only guards the loop.
            logger.LogError(ex, "Job {Job} crashed", job);
        }
    }

    private async Task RequeueUnfinishedAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var versions = await db.Versions
                .Where(v => v.Status == VersionStatus.Uploaded || v.Status == VersionStatus.Parsing)
                .OrderBy(v => v.UploadedAt).Select(v => v.Id).ToListAsync(ct);
            var diffs = await db.DiffRuns
                .Where(r => r.Status == DiffStatus.Queued || r.Status == DiffStatus.Running)
                .OrderBy(r => r.CreatedAt).Select(r => r.Id).ToListAsync(ct);

            // Versions first: a diff only runs on Ready versions.
            foreach (var id in versions)
            {
                await queue.EnqueueAsync(new ParseVersionJob(id), ct);
            }

            foreach (var id in diffs)
            {
                await queue.EnqueueAsync(new RunDiffJob(id), ct);
            }

            if (versions.Count + diffs.Count > 0)
            {
                logger.LogInformation("Re-queued {Versions} versions and {Diffs} diffs", versions.Count, diffs.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not re-queue unfinished work (database unavailable?)");
        }
    }
}

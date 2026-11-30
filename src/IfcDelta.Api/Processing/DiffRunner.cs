using IfcDelta.Api.Data;
using IfcDelta.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IfcDelta.Api.Processing;

/// <summary>Loads two parsed versions, runs <see cref="ModelDiffer"/> and stores the changes.</summary>
public sealed class DiffRunner(AppDbContext db, IProgressNotifier progress, IOptions<DiffOptions> options, ILogger<DiffRunner> logger)
{
    public async Task RunAsync(Guid runId, CancellationToken ct)
    {
        var run = await db.DiffRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null || run.Status is DiffStatus.Ready or DiffStatus.Failed)
        {
            return;
        }

        async Task Report(DiffStatus status, int? percent, string? message) =>
            await progress.NotifyAsync(new ProgressEvent("diff", run.Id, run.ProjectId, status.ToString(), percent, message), ct);

        try
        {
            await db.DiffRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, DiffStatus.Running), ct);
            await Report(DiffStatus.Running, 0, "Loading elements");

            var from = await LoadAsync(run.FromVersionId, ct);
            var to = await LoadAsync(run.ToVersionId, ct);
            await Report(DiffStatus.Running, 30, "Comparing");

            var result = ModelDiffer.Compare(from, to, options.Value);
            await Report(DiffStatus.Running, 60, $"Saving {result.Changes.Count} changes");

            await db.DiffItems.Where(i => i.DiffRunId == runId).ExecuteDeleteAsync(ct);
            foreach (var chunk in result.Changes.Chunk(VersionParser.BatchSize))
            {
                db.DiffItems.AddRange(chunk.Select(c => DiffItem.From(runId, c)));
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
            }

            var summary = result.Summary;
            var warnings = result.Warnings.ToList();
            await db.DiffRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Status, DiffStatus.Ready)
                      .SetProperty(r => r.Added, summary.Added)
                      .SetProperty(r => r.Removed, summary.Removed)
                      .SetProperty(r => r.Modified, summary.Modified)
                      .SetProperty(r => r.Unchanged, summary.Unchanged)
                      .SetProperty(r => r.Warnings, warnings)
                      .SetProperty(r => r.CompletedAt, DateTimeOffset.UtcNow),
                ct);
            await Report(DiffStatus.Ready, 100, $"+{summary.Added} −{summary.Removed} ~{summary.Modified}");
            logger.LogInformation("Diff {RunId}: +{Added} -{Removed} ~{Modified}", runId, summary.Added, summary.Removed, summary.Modified);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Diff {RunId} failed", runId);
            var error = VersionParser.Truncate($"Diff failed: {ex.Message}");
            await db.DiffRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Status, DiffStatus.Failed).SetProperty(r => r.Error, error), CancellationToken.None);
            await progress.NotifyAsync(new ProgressEvent("diff", run.Id, run.ProjectId, nameof(DiffStatus.Failed), null, error), CancellationToken.None);
        }
    }

    private async Task<List<ElementSnapshot>> LoadAsync(Guid versionId, CancellationToken ct)
    {
        // Id order = file order, so "first occurrence wins" for duplicate GlobalIds matches a direct file diff.
        var rows = await db.Elements.AsNoTracking().Where(e => e.VersionId == versionId).OrderBy(e => e.Id).ToListAsync(ct);
        return rows.ConvertAll(r => r.ToSnapshot());
    }
}

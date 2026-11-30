using IfcDelta.Api.Data;
using IfcDelta.Api.Storage;
using IfcDelta.Ifc;
using Microsoft.EntityFrameworkCore;

namespace IfcDelta.Api.Processing;

/// <summary>Parses one uploaded version with xBIM and stores its elements.</summary>
public sealed class VersionParser(AppDbContext db, IFileStore files, IProgressNotifier progress, ILogger<VersionParser> logger)
{
    internal const int BatchSize = 1000;

    public async Task RunAsync(Guid versionId, CancellationToken ct)
    {
        var version = await db.Versions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct);
        if (version is null || version.Status is VersionStatus.Ready or VersionStatus.Failed)
        {
            return; // deleted, or already handled (e.g. re-queued at start-up)
        }

        async Task Report(VersionStatus status, int? percent, string? message) =>
            await progress.NotifyAsync(new ProgressEvent("version", version.Id, version.ProjectId, status.ToString(), percent, message), ct);

        try
        {
            await SetStatusAsync(versionId, VersionStatus.Parsing, error: null, ct);
            await Report(VersionStatus.Parsing, 0, "Reading IFC file");

            await using var file = await files.GetLocalFileAsync(version.StorageKey, ct)
                ?? throw new FileNotFoundException("The uploaded file is missing from storage.");
            var snapshots = await Task.Run(() => IfcModelReader.Read(file.Path), ct);
            await Report(VersionStatus.Parsing, 50, $"Saving {snapshots.Count} elements");

            // Idempotent: a retry after a crash starts from a clean slate.
            await db.Elements.Where(e => e.VersionId == versionId).ExecuteDeleteAsync(ct);

            var saved = 0;
            foreach (var chunk in snapshots.Chunk(BatchSize))
            {
                db.Elements.AddRange(chunk.Select(s => ElementRow.From(versionId, s)));
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                saved += chunk.Length;
                await Report(VersionStatus.Parsing, 50 + (50 * saved / Math.Max(1, snapshots.Count)), $"Saved {saved}/{snapshots.Count}");
            }

            await db.Versions.Where(v => v.Id == versionId).ExecuteUpdateAsync(
                s => s.SetProperty(v => v.Status, VersionStatus.Ready)
                      .SetProperty(v => v.ElementCount, snapshots.Count)
                      .SetProperty(v => v.ParsedAt, DateTimeOffset.UtcNow),
                ct);
            await Report(VersionStatus.Ready, 100, $"{snapshots.Count} elements");
            logger.LogInformation("Parsed version {VersionId}: {Count} elements", versionId, snapshots.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Parsing version {VersionId} failed", versionId);
            var error = Truncate($"Could not read the IFC file: {ex.Message}");
            await SetStatusAsync(versionId, VersionStatus.Failed, error, CancellationToken.None);
            await progress.NotifyAsync(new ProgressEvent("version", version.Id, version.ProjectId, nameof(VersionStatus.Failed), null, error), CancellationToken.None);
        }
    }

    private Task SetStatusAsync(Guid versionId, VersionStatus status, string? error, CancellationToken ct) =>
        db.Versions.Where(v => v.Id == versionId).ExecuteUpdateAsync(
            s => s.SetProperty(v => v.Status, status).SetProperty(v => v.Error, error), ct);

    internal static string Truncate(string s) => s.Length <= 1000 ? s : s[..1000];
}

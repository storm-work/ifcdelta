using IfcDelta.Api.Data;
using IfcDelta.Api.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IfcDelta.Api.Processing;

public sealed class DemoOptions
{
    public const string Section = "Demo";

    /// <summary>When true and the database has no projects, load the sample pairs and compare them.</summary>
    public bool SeedSamples { get; set; }

    /// <summary>Folder with one sub-folder per pair (<c>*-v1.ifc</c> + <c>*-v2.ifc</c>). Relative to the content root.</summary>
    public string SamplesPath { get; set; } = "samples";

    /// <summary>Public demo: uploads, new projects and diffs allowed per client IP per hour. 0 = unlimited.</summary>
    public int WritesPerHour { get; set; }

    /// <summary>Public demo: delete projects that are not samples after this many hours. 0 = keep forever.</summary>
    public int DeleteUploadsAfterHours { get; set; }

    /// <summary>Public demo: "ask the diff" questions allowed per client IP per hour. 0 = unlimited.</summary>
    public int AsksPerHour { get; set; }
}

/// <summary>
/// Gives a fresh demo (docker compose, public demo) something to look at: each sample pair becomes a project
/// with two versions and a finished comparison. Runs once, only on an empty database.
/// </summary>
public sealed class DemoSeeder(
    IServiceScopeFactory scopes,
    JobQueue queue,
    IOptions<DemoOptions> options,
    IWebHostEnvironment env,
    TimeProvider clock,
    ILogger<DemoSeeder> logger) : BackgroundService
{
    /// <summary>Friendly names for the bundled samples (see samples/SOURCES.md); other folders use their folder name.</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["large-building"] = "Sample: office building (Revit, IFC2x3)",
        ["bsi-simple-scene"] = "Sample: buildingSMART house (SketchUp, IFC4)",
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.SeedSamples)
        {
            return;
        }

        try
        {
            await SeedAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Seeding the demo samples failed");
        }
    }

    internal async Task SeedAsync(CancellationToken ct)
    {
        var root = Path.Combine(env.ContentRootPath, options.Value.SamplesPath);
        var pairs = FindPairs(root);
        if (pairs.Count == 0)
        {
            logger.LogWarning("No sample pairs found in {Root}", root);
            return;
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            if (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Projects.AnyAsync(ct))
            {
                return; // never touch a database that is already in use
            }
        }

        // The list is newest first, so add the main demo (large-building) last to put it on top.
        foreach (var (folder, v1, v2) in pairs.OrderBy(p => p.Folder.Equals("large-building", StringComparison.OrdinalIgnoreCase)))
        {
            await SeedPairAsync(Names.GetValueOrDefault(folder, folder), v1, v2, ct);
        }
    }

    internal static List<(string Folder, string V1, string V2)> FindPairs(string root)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        return [.. Directory.GetDirectories(root)
            .Order(StringComparer.Ordinal)
            .Select(dir => (
                Folder: Path.GetFileName(dir),
                V1: Directory.GetFiles(dir, "*-v1.ifc").FirstOrDefault(),
                V2: Directory.GetFiles(dir, "*-v2.ifc").FirstOrDefault()))
            .Where(p => p.V1 is not null && p.V2 is not null)
            .Select(p => (p.Folder, p.V1!, p.V2!))];
    }

    private async Task SeedPairAsync(string name, string v1Path, string v2Path, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<IFileStore>();

        var project = new Project { Id = Guid.CreateVersion7(), Name = name, CreatedAt = clock.GetUtcNow(), IsSample = true };
        db.Projects.Add(project);
        var v1 = await AddVersionAsync(db, files, project.Id, v1Path, "v1", ct);
        var v2 = await AddVersionAsync(db, files, project.Id, v2Path, "v2", ct);
        await db.SaveChangesAsync(ct);
        await queue.EnqueueAsync(new ParseVersionJob(v1.Id), ct);
        await queue.EnqueueAsync(new ParseVersionJob(v2.Id), ct);

        // The worker handles one job at a time; wait for both parses before queuing the diff.
        var deadline = clock.GetUtcNow().AddMinutes(5);
        while (true)
        {
            var statuses = await db.Versions.AsNoTracking()
                .Where(v => v.Id == v1.Id || v.Id == v2.Id).Select(v => v.Status).ToListAsync(ct);
            if (statuses.Any(s => s == VersionStatus.Failed))
            {
                logger.LogWarning("Sample {Name}: a version failed to parse; no comparison created", name);
                return;
            }

            if (statuses.All(s => s == VersionStatus.Ready))
            {
                break;
            }

            if (clock.GetUtcNow() > deadline)
            {
                logger.LogWarning("Sample {Name}: parsing timed out", name);
                return;
            }

            await Task.Delay(500, ct);
        }

        var run = new DiffRun
        {
            Id = Guid.CreateVersion7(),
            ProjectId = project.Id,
            FromVersionId = v1.Id,
            ToVersionId = v2.Id,
            Status = DiffStatus.Queued,
            CreatedAt = clock.GetUtcNow(),
        };
        db.DiffRuns.Add(run);
        await db.SaveChangesAsync(ct);
        await queue.EnqueueAsync(new RunDiffJob(run.Id), ct);
        logger.LogInformation("Seeded sample project {Name}", name);
    }

    private async Task<ModelVersion> AddVersionAsync(AppDbContext db, IFileStore files, Guid projectId, string path, string label, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        var key = $"{projectId}/{id}.ifc";
        await using (var source = File.OpenRead(path))
        {
            await files.SaveAsync(key, source, ct);
        }

        var version = new ModelVersion
        {
            Id = id,
            ProjectId = projectId,
            Label = label,
            FileName = Path.GetFileName(path),
            FileSize = new FileInfo(path).Length,
            StorageKey = key,
            Status = VersionStatus.Uploaded,
            UploadedAt = clock.GetUtcNow(),
        };
        db.Versions.Add(version);
        return version;
    }
}

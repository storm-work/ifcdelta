using System.Text.Json;
using IfcDelta.Api.Ai;
using IfcDelta.Api.Data;
using IfcDelta.Api.Processing;
using IfcDelta.Api.Storage;
using IfcDelta.Core;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace IfcDelta.Api.Endpoints;

public static class ApiEndpoints
{
    /// <summary>Filter value for elements without a storey.</summary>
    public const string NoStorey = "(none)";

    public const int MaxPageSize = 500;

    public static void MapIfcDeltaApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/info", GetInfo).WithTags("Info");
        api.MapAskEndpoint();

        var projects = api.MapGroup("/projects").WithTags("Projects");
        projects.MapPost("/", CreateProject).RequireRateLimiting(DemoGuards.WritesPolicy);
        projects.MapGet("/", ListProjects);
        projects.MapGet("/{id:guid}", GetProject).WithName(nameof(GetProject));

        var versions = api.WithTags("Versions");
        versions.MapPost("/projects/{id:guid}/versions", UploadVersion)
            .DisableAntiforgery() // JSON/multipart API without cookie auth
            .RequireRateLimiting(DemoGuards.WritesPolicy)
            .Accepts<IFormFile>("multipart/form-data");
        versions.MapGet("/projects/{id:guid}/versions", ListVersions);
        versions.MapGet("/versions/{id:guid}", GetVersion).WithName(nameof(GetVersion));
        versions.MapGet("/versions/{id:guid}/file", GetVersionFile);

        var diffs = api.WithTags("Diffs");
        diffs.MapPost("/projects/{id:guid}/diffs", CreateDiff).RequireRateLimiting(DemoGuards.WritesPolicy);
        diffs.MapGet("/projects/{id:guid}/diffs", ListDiffs);
        diffs.MapGet("/diffs/{id:guid}", GetDiff).WithName(nameof(GetDiff));
        diffs.MapGet("/diffs/{id:guid}/items", GetDiffItems);
        diffs.MapGet("/diffs/{id:guid}/items/{globalId}", GetDiffItem);
        diffs.MapGet("/diffs/{id:guid}/changes", GetChangeMap);
        diffs.MapGet("/diffs/{id:guid}/export", ExportDiff);
    }

    private static ProblemHttpResult Problem(int status, string detail) => TypedResults.Problem(detail, statusCode: status);

    internal static Ok<ApiInfoDto> GetInfo(IOptions<DemoOptions> demo, IOptions<UploadOptions> uploads, IAiProviders ai)
    {
        var d = demo.Value;
        return TypedResults.Ok(new ApiInfoDto(
            d.SeedSamples,
            d.DeleteUploadsAfterHours > 0 ? d.DeleteUploadsAfterHours : null,
            d.WritesPerHour > 0 ? d.WritesPerHour : null,
            (int)(uploads.Value.MaxBytes / (1024 * 1024)),
            // Set by Render (and could be by any host): lets the deploy workflow confirm which commit is live.
            Environment.GetEnvironmentVariable("RENDER_GIT_COMMIT") ?? Environment.GetEnvironmentVariable("SOURCE_COMMIT"),
            ai.All.Count > 0,
            d.AsksPerHour > 0 ? d.AsksPerHour : null));
    }

    // ---------------- Projects ----------------

    internal static async Task<Results<CreatedAtRoute<ProjectDto>, ProblemHttpResult>> CreateProject(
        CreateProjectRequest request, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
        {
            return Problem(400, "Name is required (1–200 characters).");
        }

        var project = new Project { Id = Guid.CreateVersion7(), Name = name, CreatedAt = clock.GetUtcNow() };
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        return TypedResults.CreatedAtRoute(ProjectDto.From(project), nameof(GetProject), new { id = project.Id });
    }

    internal static async Task<Ok<List<ProjectDto>>> ListProjects(AppDbContext db, CancellationToken ct) =>
        TypedResults.Ok(await db.Projects.AsNoTracking().OrderByDescending(p => p.CreatedAt)
            .Select(p => new ProjectDto(p.Id, p.Name, p.CreatedAt, p.IsSample)).ToListAsync(ct));

    internal static async Task<Results<Ok<ProjectDto>, NotFound>> GetProject(Guid id, AppDbContext db, CancellationToken ct) =>
        await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct) is { } p
            ? TypedResults.Ok(ProjectDto.From(p))
            : TypedResults.NotFound();

    // ---------------- Versions ----------------

    internal static async Task<Results<AcceptedAtRoute<VersionDto>, NotFound, ProblemHttpResult>> UploadVersion(
        Guid id,
        IFormFile file,
        [FromForm] string? label,
        AppDbContext db,
        IFileStore files,
        JobQueue queue,
        IOptions<UploadOptions> uploads,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var head = new byte[64];
        int read;
        await using (var peek = file.OpenReadStream())
        {
            read = await peek.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        }

        var fileName = UploadValidation.SafeFileName(file.FileName);
        if (UploadValidation.Validate(fileName, file.Length, head.AsSpan(0, read), uploads.Value.MaxBytes) is { } error)
        {
            return Problem(400, error);
        }

        var versionId = Guid.CreateVersion7();
        var key = $"{id}/{versionId}.ifc";
        await using (var content = file.OpenReadStream())
        {
            await files.SaveAsync(key, content, ct);
        }

        var version = new ModelVersion
        {
            Id = versionId,
            ProjectId = id,
            Label = string.IsNullOrWhiteSpace(label) ? Path.GetFileNameWithoutExtension(fileName) : label.Trim()[..Math.Min(label.Trim().Length, 200)],
            FileName = fileName,
            FileSize = file.Length,
            StorageKey = key,
            Status = VersionStatus.Uploaded,
            UploadedAt = clock.GetUtcNow(),
        };
        db.Versions.Add(version);
        await db.SaveChangesAsync(ct);
        await queue.EnqueueAsync(new ParseVersionJob(version.Id), ct);

        return TypedResults.AcceptedAtRoute(VersionDto.From(version), nameof(GetVersion), new { id = version.Id });
    }

    internal static async Task<Results<Ok<List<VersionDto>>, NotFound>> ListVersions(Guid id, AppDbContext db, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var list = await db.Versions.AsNoTracking().Where(v => v.ProjectId == id).OrderBy(v => v.UploadedAt).ToListAsync(ct);
        return TypedResults.Ok(list.ConvertAll(VersionDto.From));
    }

    internal static async Task<Results<Ok<VersionDto>, NotFound>> GetVersion(Guid id, AppDbContext db, CancellationToken ct) =>
        await db.Versions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, ct) is { } v
            ? TypedResults.Ok(VersionDto.From(v))
            : TypedResults.NotFound();

    /// <summary>The raw IFC file, for the in-browser 3D viewer.</summary>
    internal static async Task<Results<FileStreamHttpResult, NotFound>> GetVersionFile(
        Guid id, AppDbContext db, IFileStore files, CancellationToken ct)
    {
        var v = await db.Versions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        var stream = v is null ? null : await files.OpenReadAsync(v.StorageKey, ct);
        return v is null || stream is null
            ? TypedResults.NotFound()
            : TypedResults.Stream(stream, "application/octet-stream", v.FileName, enableRangeProcessing: true);
    }

    // ---------------- Diffs ----------------

    internal static async Task<Results<Ok<DiffRunDto>, AcceptedAtRoute<DiffRunDto>, NotFound, ProblemHttpResult>> CreateDiff(
        Guid id, CreateDiffRequest request, AppDbContext db, JobQueue queue, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        if (request.FromVersionId == request.ToVersionId)
        {
            return Problem(400, "Pick two different versions.");
        }

        var versions = await db.Versions.AsNoTracking()
            .Where(v => v.ProjectId == id && (v.Id == request.FromVersionId || v.Id == request.ToVersionId))
            .ToListAsync(ct);
        if (versions.Count != 2)
        {
            return Problem(400, "Both versions must belong to this project.");
        }

        if (versions.FirstOrDefault(v => v.Status != VersionStatus.Ready) is { } notReady)
        {
            return Problem(409, $"Version '{notReady.Label}' is {notReady.Status}, not Ready.");
        }

        // Same pair already compared (or in progress): reuse it.
        var existing = await db.DiffRuns.AsNoTracking()
            .Where(r => r.ProjectId == id && r.FromVersionId == request.FromVersionId && r.ToVersionId == request.ToVersionId
                        && r.Status != DiffStatus.Failed)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return TypedResults.Ok(DiffRunDto.From(existing));
        }

        var run = new DiffRun
        {
            Id = Guid.CreateVersion7(),
            ProjectId = id,
            FromVersionId = request.FromVersionId,
            ToVersionId = request.ToVersionId,
            Status = DiffStatus.Queued,
            CreatedAt = clock.GetUtcNow(),
        };
        db.DiffRuns.Add(run);
        await db.SaveChangesAsync(ct);
        await queue.EnqueueAsync(new RunDiffJob(run.Id), ct);
        return TypedResults.AcceptedAtRoute(DiffRunDto.From(run), nameof(GetDiff), new { id = run.Id });
    }

    internal static async Task<Results<Ok<List<DiffRunDto>>, NotFound>> ListDiffs(Guid id, AppDbContext db, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var runs = await db.DiffRuns.AsNoTracking().Where(r => r.ProjectId == id).OrderByDescending(r => r.CreatedAt).ToListAsync(ct);
        return TypedResults.Ok(runs.ConvertAll(DiffRunDto.From));
    }

    internal static async Task<Results<Ok<DiffSummaryDto>, NotFound>> GetDiff(Guid id, AppDbContext db, CancellationToken ct)
    {
        var run = await db.DiffRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (run is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await BuildSummaryAsync(run, db, ct));
    }

    private static async Task<DiffSummaryDto> BuildSummaryAsync(DiffRun run, AppDbContext db, CancellationToken ct)
    {
        var counts = await db.DiffItems.AsNoTracking()
            .Where(i => i.DiffRunId == run.Id)
            .GroupBy(i => new { i.IfcClass, i.ChangeType })
            .Select(g => new { g.Key.IfcClass, g.Key.ChangeType, Count = g.Count() })
            .ToListAsync(ct);

        var byClass = counts
            .GroupBy(c => c.IfcClass)
            .Select(g => new ClassCountDto(
                g.Key,
                g.Where(c => c.ChangeType == ChangeType.Added).Sum(c => c.Count),
                g.Where(c => c.ChangeType == ChangeType.Removed).Sum(c => c.Count),
                g.Where(c => c.ChangeType == ChangeType.Modified).Sum(c => c.Count)))
            .OrderByDescending(c => c.Added + c.Removed + c.Modified)
            .ThenBy(c => c.IfcClass, StringComparer.Ordinal)
            .ToList();

        var storeys = await db.DiffItems.AsNoTracking()
            .Where(i => i.DiffRunId == run.Id)
            .Select(i => i.Storey).Distinct().OrderBy(s => s).ToListAsync(ct);

        return new DiffSummaryDto(DiffRunDto.From(run), byClass, storeys);
    }

    internal static async Task<Results<Ok<PagedResult<DiffItemDto>>, NotFound, ProblemHttpResult>> GetDiffItems(
        Guid id,
        string? type,
        string? ifcClass,
        string? storey,
        string? q,
        int? page,
        int? pageSize,
        AppDbContext db,
        CancellationToken ct)
    {
        if (!await db.DiffRuns.AnyAsync(r => r.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var query = db.DiffItems.AsNoTracking().Where(i => i.DiffRunId == id);

        if (!string.IsNullOrEmpty(type))
        {
            if (!Enum.TryParse<ChangeType>(type, ignoreCase: true, out var changeType) || !Enum.IsDefined(changeType))
            {
                return Problem(400, "type must be Added, Removed or Modified.");
            }

            query = query.Where(i => i.ChangeType == changeType);
        }

        if (!string.IsNullOrEmpty(ifcClass))
        {
            query = query.Where(i => i.IfcClass == ifcClass);
        }

        if (storey == NoStorey)
        {
            query = query.Where(i => i.Storey == null);
        }
        else if (!string.IsNullOrEmpty(storey))
        {
            query = query.Where(i => i.Storey == storey);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = "%" + EscapeLike(q.Trim()) + "%";
            query = query.Where(i => EF.Functions.ILike(i.GlobalId, pattern, @"\")
                                     || (i.Name != null && EF.Functions.ILike(i.Name, pattern, @"\")));
        }

        var size = Math.Clamp(pageSize ?? 50, 1, MaxPageSize);
        var number = Math.Max(page ?? 1, 1);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(i => i.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);

        return TypedResults.Ok(new PagedResult<DiffItemDto>(items.ConvertAll(DiffItemDto.From), number, size, total));
    }

    internal static string EscapeLike(string s) =>
        s.Replace(@"\", @"\\", StringComparison.Ordinal)
         .Replace("%", @"\%", StringComparison.Ordinal)
         .Replace("_", @"\_", StringComparison.Ordinal);

    /// <summary>Every changed element as (GlobalId, change type), unpaged: the 3D viewer colours the model with it.</summary>
    internal static async Task<Results<Ok<List<ChangeMapEntry>>, NotFound>> GetChangeMap(Guid id, AppDbContext db, CancellationToken ct)
    {
        if (!await db.DiffRuns.AnyAsync(r => r.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await db.DiffItems.AsNoTracking()
            .Where(i => i.DiffRunId == id)
            .OrderBy(i => i.Id)
            .Select(i => new ChangeMapEntry(i.GlobalId, i.ChangeType))
            .ToListAsync(ct));
    }

    internal static async Task<Results<Ok<ElementDetailDto>, NotFound>> GetDiffItem(
        Guid id, string globalId, AppDbContext db, CancellationToken ct)
    {
        var run = await db.DiffRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        var item = run is null
            ? null
            : await db.DiffItems.AsNoTracking().FirstOrDefaultAsync(i => i.DiffRunId == id && i.GlobalId == globalId, ct);
        if (run is null || item is null)
        {
            return TypedResults.NotFound();
        }

        // First occurrence wins, matching the diff engine.
        Task<ElementRow?> Load(Guid versionId) => db.Elements.AsNoTracking()
            .Where(e => e.VersionId == versionId && e.GlobalId == globalId)
            .OrderBy(e => e.Id).FirstOrDefaultAsync(ct);

        var before = await Load(run.FromVersionId);
        var after = await Load(run.ToVersionId);
        return TypedResults.Ok(new ElementDetailDto(
            DiffItemDto.From(item),
            before is null ? null : ElementDto.From(before),
            after is null ? null : ElementDto.From(after)));
    }

    internal static async Task<IResult> ExportDiff(
        Guid id, string? format, AppDbContext db, IOptions<HttpJsonOptions> json, CancellationToken ct)
    {
        var run = await db.DiffRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (run is null)
        {
            return TypedResults.NotFound();
        }

        if (run.Status != DiffStatus.Ready)
        {
            return Problem(409, $"The diff is {run.Status}, not Ready.");
        }

        var items = db.DiffItems.AsNoTracking().Where(i => i.DiffRunId == id).OrderBy(i => i.Id);
        var baseName = $"ifcdelta-{id:N}";

        switch (format?.ToLowerInvariant() ?? "csv")
        {
            case "csv":
                return TypedResults.Stream(
                    async stream =>
                    {
                        await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                        await CsvExport.WriteAsync(writer, items.AsAsyncEnumerable(), ct);
                    },
                    "text/csv; charset=utf-8",
                    baseName + ".csv");

            case "json":
                var summary = await BuildSummaryAsync(run, db, ct);
                var list = await items.ToListAsync(ct);
                var report = new { summary.Run, summary.ByClass, Items = list.ConvertAll(DiffItemDto.From) };
                var bytes = JsonSerializer.SerializeToUtf8Bytes(report, json.Value.SerializerOptions);
                return TypedResults.File(bytes, "application/json", baseName + ".json");

            default:
                return Problem(400, "format must be csv or json.");
        }
    }
}

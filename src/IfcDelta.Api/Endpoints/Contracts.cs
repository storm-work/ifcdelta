using IfcDelta.Api.Data;
using IfcDelta.Core;

namespace IfcDelta.Api.Endpoints;

public sealed record CreateProjectRequest(string Name);

public sealed record CreateDiffRequest(Guid FromVersionId, Guid ToVersionId);

public sealed record ProjectDto(Guid Id, string Name, DateTimeOffset CreatedAt, bool IsSample)
{
    public static ProjectDto From(Project p) => new(p.Id, p.Name, p.CreatedAt, p.IsSample);
}

/// <summary>What the UI needs to know about this deployment (public-demo notices).</summary>
/// <param name="Demo">True on the public demo (samples seeded).</param>
/// <param name="UploadRetentionHours">Uploaded projects are deleted after this many hours; null = kept.</param>
/// <param name="WritesPerHour">Uploads/projects/diffs allowed per client per hour; null = unlimited.</param>
/// <param name="MaxUploadMb">Largest accepted IFC file.</param>
/// <param name="Commit">Git commit of the running build, when the host provides it.</param>
/// <param name="Ai">True when "ask the diff" has at least one AI provider configured.</param>
/// <param name="AsksPerHour">AI questions allowed per client per hour; null = unlimited.</param>
public sealed record ApiInfoDto(
    bool Demo, int? UploadRetentionHours, int? WritesPerHour, int MaxUploadMb, string? Commit = null, bool Ai = false, int? AsksPerHour = null);

public sealed record VersionDto(
    Guid Id,
    Guid ProjectId,
    string Label,
    string FileName,
    long FileSize,
    VersionStatus Status,
    string? Error,
    int ElementCount,
    DateTimeOffset UploadedAt,
    DateTimeOffset? ParsedAt)
{
    public static VersionDto From(ModelVersion v) =>
        new(v.Id, v.ProjectId, v.Label, v.FileName, v.FileSize, v.Status, v.Error, v.ElementCount, v.UploadedAt, v.ParsedAt);
}

public sealed record DiffRunDto(
    Guid Id,
    Guid ProjectId,
    Guid FromVersionId,
    Guid ToVersionId,
    DiffStatus Status,
    string? Error,
    int Added,
    int Removed,
    int Modified,
    int Unchanged,
    IReadOnlyList<string> Warnings,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt)
{
    public static DiffRunDto From(DiffRun r) => new(
        r.Id, r.ProjectId, r.FromVersionId, r.ToVersionId, r.Status, r.Error,
        r.Added, r.Removed, r.Modified, r.Unchanged, r.Warnings, r.CreatedAt, r.CompletedAt);
}

/// <summary>Everything the summary cards and table filters need.</summary>
public sealed record DiffSummaryDto(DiffRunDto Run, IReadOnlyList<ClassCountDto> ByClass, IReadOnlyList<string?> Storeys);

public sealed record ClassCountDto(string IfcClass, int Added, int Removed, int Modified);

public sealed record DiffItemDto(
    string GlobalId,
    ChangeType ChangeType,
    string IfcClass,
    string? Name,
    string? Storey,
    double? MovedBy,
    IReadOnlyList<FieldChange> Changes)
{
    public static DiffItemDto From(DiffItem i) => new(i.GlobalId, i.ChangeType, i.IfcClass, i.Name, i.Storey, i.MovedBy, i.Changes);
}

/// <summary>Compact entry for colouring the 3D viewer.</summary>
public sealed record ChangeMapEntry(string GlobalId, ChangeType ChangeType);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public sealed record ElementDto(
    string GlobalId,
    string IfcClass,
    string? Name,
    string? Storey,
    Point3? Location,
    IReadOnlyDictionary<string, string?> Properties)
{
    public static ElementDto From(ElementRow e)
    {
        var s = e.ToSnapshot();
        var sorted = new SortedDictionary<string, string?>(e.Properties, StringComparer.Ordinal);
        return new(s.GlobalId, s.IfcClass, s.Name, s.Storey, s.Location, sorted);
    }
}

/// <summary>A changed element with its full before (v1) and after (v2) state.</summary>
public sealed record ElementDetailDto(DiffItemDto Item, ElementDto? Before, ElementDto? After);

using IfcDelta.Core;

namespace IfcDelta.Api.Data;

public enum VersionStatus
{
    Uploaded,
    Parsing,
    Ready,
    Failed,
}

public enum DiffStatus
{
    Queued,
    Running,
    Ready,
    Failed,
}

/// <summary>A container for the versions of one building model.</summary>
public sealed class Project
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Created by the demo seeder. Sample projects are never deleted by the demo clean-up.</summary>
    public bool IsSample { get; set; }
}

/// <summary>One uploaded IFC file. Parsed in the background into <see cref="ElementRow"/>s.</summary>
public sealed class ModelVersion
{
    public Guid Id { get; set; }

    public Guid ProjectId { get; set; }

    public required string Label { get; set; }

    public required string FileName { get; set; }

    public long FileSize { get; set; }

    /// <summary>Key of the raw IFC file in the <see cref="Storage.IFileStore"/>.</summary>
    public required string StorageKey { get; set; }

    public VersionStatus Status { get; set; }

    public string? Error { get; set; }

    public int ElementCount { get; set; }

    public DateTimeOffset UploadedAt { get; set; }

    public DateTimeOffset? ParsedAt { get; set; }
}

/// <summary>A persisted <see cref="ElementSnapshot"/> of one element in one version.</summary>
public sealed class ElementRow
{
    public long Id { get; set; }

    public Guid VersionId { get; set; }

    public required string GlobalId { get; set; }

    public required string IfcClass { get; set; }

    public string? Name { get; set; }

    public string? Storey { get; set; }

    /// <summary>Flattened "Set.Property" values, stored as jsonb.</summary>
    public Dictionary<string, string?> Properties { get; set; } = [];

    /// <summary>Keys in <see cref="Properties"/> that hold numbers (text[]).</summary>
    public List<string> NumericKeys { get; set; } = [];

    /// <summary>Absolute placement origin in metres (all three set, or all null).</summary>
    public double? X { get; set; }

    public double? Y { get; set; }

    public double? Z { get; set; }

    public static ElementRow From(Guid versionId, ElementSnapshot s) => new()
    {
        VersionId = versionId,
        GlobalId = s.GlobalId,
        IfcClass = s.IfcClass,
        Name = s.Name,
        Storey = s.Storey,
        Properties = new Dictionary<string, string?>(s.Properties, StringComparer.Ordinal),
        NumericKeys = s.NumericProperties?.Order(StringComparer.Ordinal).ToList() ?? [],
        X = s.Location?.X,
        Y = s.Location?.Y,
        Z = s.Location?.Z,
    };

    public ElementSnapshot ToSnapshot() => new(
        GlobalId,
        IfcClass,
        Name,
        Storey,
        Properties,
        X is { } x && Y is { } y && Z is { } z ? new Point3(x, y, z) : null,
        new HashSet<string>(NumericKeys, StringComparer.Ordinal));
}

/// <summary>Raw file content for <see cref="Storage.DbFileStore"/> (Storage:Provider = Database).</summary>
public sealed class StoredFile
{
    public required string Key { get; set; }

    public required byte[] Content { get; set; }

    public long Size { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A comparison of two versions of the same project.</summary>
public sealed class DiffRun
{
    public Guid Id { get; set; }

    public Guid ProjectId { get; set; }

    public Guid FromVersionId { get; set; }

    public Guid ToVersionId { get; set; }

    public DiffStatus Status { get; set; }

    public string? Error { get; set; }

    public int Added { get; set; }

    public int Removed { get; set; }

    public int Modified { get; set; }

    public int Unchanged { get; set; }

    public List<string> Warnings { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>One changed element in a <see cref="DiffRun"/>. Rows are inserted in the engine's order, so Id order = report order.</summary>
public sealed class DiffItem
{
    public long Id { get; set; }

    public Guid DiffRunId { get; set; }

    public required string GlobalId { get; set; }

    public ChangeType ChangeType { get; set; }

    public required string IfcClass { get; set; }

    public string? Name { get; set; }

    public string? Storey { get; set; }

    public double? MovedBy { get; set; }

    /// <summary>Field-level changes, stored as jsonb.</summary>
    public List<FieldChange> Changes { get; set; } = [];

    public static DiffItem From(Guid runId, ElementChange c) => new()
    {
        DiffRunId = runId,
        GlobalId = c.GlobalId,
        ChangeType = c.ChangeType,
        IfcClass = c.IfcClass,
        Name = c.Name,
        Storey = c.Storey,
        MovedBy = c.MovedBy,
        Changes = [.. c.Changes],
    };
}

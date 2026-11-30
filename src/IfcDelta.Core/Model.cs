namespace IfcDelta.Core;

/// <summary>A point in model space, in metres.</summary>
public readonly record struct Point3(double X, double Y, double Z)
{
    public double DistanceTo(Point3 other)
    {
        var dx = X - other.X;
        var dy = Y - other.Y;
        var dz = Z - other.Z;
        return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    public override string ToString() =>
        FormattableString.Invariant($"({X:0.###}, {Y:0.###}, {Z:0.###})");
}

/// <summary>
/// A flattened, schema-independent snapshot of one IFC element in one model version.
/// Produced by a parser (e.g. IfcDelta.Ifc); compared by <see cref="ModelDiffer"/>.
/// </summary>
/// <param name="GlobalId">IFC GlobalId (22-char base64, case-sensitive). The identity used for diffing.</param>
/// <param name="IfcClass">IFC entity name, e.g. "IfcWall".</param>
/// <param name="Name">IfcRoot.Name, if any.</param>
/// <param name="Storey">Name of the containing building storey, if any.</param>
/// <param name="Properties">
/// Flattened properties keyed "SetName.PropertyName" (property sets, quantity sets, type info).
/// Values are invariant-culture strings; null means "present but no value".
/// </param>
/// <param name="Location">Absolute placement origin in metres, if the element has a placement.</param>
/// <param name="NumericProperties">
/// Keys in <paramref name="Properties"/> whose values are numbers in the source model (measures, quantities, counts).
/// Only these are compared with a numeric tolerance; everything else is compared as exact text,
/// so a label such as "007" → "7" is reported as a change.
/// </param>
public sealed record ElementSnapshot(
    string GlobalId,
    string IfcClass,
    string? Name,
    string? Storey,
    IReadOnlyDictionary<string, string?> Properties,
    Point3? Location = null,
    IReadOnlySet<string>? NumericProperties = null)
{
    /// <summary>True when <paramref name="key"/> holds a numeric value in this element.</summary>
    public bool IsNumeric(string key) => NumericProperties?.Contains(key) == true;
}

public enum ChangeType
{
    Added,
    Removed,
    Modified,
}

/// <summary>What kind of field changed on a modified element.</summary>
public enum FieldKind
{
    /// <summary>A core attribute: class, name or storey.</summary>
    Attribute,

    /// <summary>A property-set / quantity / type value.</summary>
    Property,

    /// <summary>The element's placement moved more than the tolerance.</summary>
    Location,
}

/// <summary>One field that differs between the two versions. Before/After are null when the field is absent on that side.</summary>
public sealed record FieldChange(FieldKind Kind, string Key, string? Before, string? After);

/// <summary>The diff of one element.</summary>
public sealed record ElementChange(
    string GlobalId,
    ChangeType ChangeType,
    string IfcClass,
    string? Name,
    string? Storey,
    IReadOnlyList<FieldChange> Changes,
    double? MovedBy = null);

/// <summary>Counts for the summary cards, overall and per IFC class.</summary>
public sealed record DiffSummary(
    int Added,
    int Removed,
    int Modified,
    int Unchanged,
    IReadOnlyDictionary<string, ChangeCounts> ByClass);

public sealed record ChangeCounts(int Added, int Removed, int Modified);

/// <summary>The full result of comparing two model versions.</summary>
public sealed record DiffResult(
    IReadOnlyList<ElementChange> Changes,
    DiffSummary Summary,
    IReadOnlyList<string> Warnings);

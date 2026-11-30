using System.Globalization;

namespace IfcDelta.Core;

/// <summary>
/// Compares two model versions element by element, matching on IFC GlobalId.
/// Pure and deterministic: no I/O, output sorted by change type, class, then GlobalId.
/// </summary>
public static class ModelDiffer
{
    public const string ClassKey = "IfcClass";
    public const string NameKey = "Name";
    public const string StoreyKey = "Storey";
    public const string LocationKey = "Location";

    public static DiffResult Compare(
        IEnumerable<ElementSnapshot> from,
        IEnumerable<ElementSnapshot> to,
        DiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        options ??= DiffOptions.Default;

        var warnings = new List<string>();
        var before = IndexByGlobalId(from, "from", warnings);
        var after = IndexByGlobalId(to, "to", warnings);

        var changes = new List<ElementChange>();
        var unchanged = 0;

        foreach (var (id, old) in before)
        {
            if (!after.TryGetValue(id, out var current))
            {
                changes.Add(new ElementChange(id, ChangeType.Removed, old.IfcClass, old.Name, old.Storey, []));
                continue;
            }

            var fieldChanges = CompareElement(old, current, options, out var movedBy);
            if (fieldChanges.Count == 0)
            {
                unchanged++;
            }
            else
            {
                changes.Add(new ElementChange(
                    id, ChangeType.Modified, current.IfcClass, current.Name, current.Storey, fieldChanges, movedBy));
            }
        }

        foreach (var (id, added) in after)
        {
            if (!before.ContainsKey(id))
            {
                changes.Add(new ElementChange(id, ChangeType.Added, added.IfcClass, added.Name, added.Storey, []));
            }
        }

        changes.Sort(static (a, b) =>
        {
            var c = a.ChangeType.CompareTo(b.ChangeType);
            if (c != 0)
            {
                return c;
            }

            c = string.CompareOrdinal(a.IfcClass, b.IfcClass);
            return c != 0 ? c : string.CompareOrdinal(a.GlobalId, b.GlobalId);
        });

        return new DiffResult(changes, Summarise(changes, unchanged), warnings);
    }

    private static Dictionary<string, ElementSnapshot> IndexByGlobalId(
        IEnumerable<ElementSnapshot> elements, string side, List<string> warnings)
    {
        // GlobalIds are base64-like and case-sensitive: compare ordinally.
        var index = new Dictionary<string, ElementSnapshot>(StringComparer.Ordinal);
        foreach (var e in elements)
        {
            if (string.IsNullOrWhiteSpace(e.GlobalId))
            {
                warnings.Add($"Skipped a {e.IfcClass} without a GlobalId in the '{side}' model.");
                continue;
            }

            if (!index.TryAdd(e.GlobalId, e))
            {
                warnings.Add($"Duplicate GlobalId '{e.GlobalId}' in the '{side}' model; kept the first occurrence.");
            }
        }

        return index;
    }

    private static List<FieldChange> CompareElement(
        ElementSnapshot old, ElementSnapshot current, DiffOptions options, out double? movedBy)
    {
        var result = new List<FieldChange>();
        movedBy = null;

        AddIfDifferent(result, FieldKind.Attribute, ClassKey, old.IfcClass, current.IfcClass);
        if (options.CompareNames)
        {
            AddIfDifferent(result, FieldKind.Attribute, NameKey, old.Name, current.Name);
        }

        AddIfDifferent(result, FieldKind.Attribute, StoreyKey, old.Storey, current.Storey);

        // Union of property keys, in a stable order.
        var keys = old.Properties.Keys
            .Union(current.Properties.Keys, StringComparer.Ordinal)
            .Where(k => !options.IgnoredProperties.Contains(k))
            .OrderBy(k => k, StringComparer.Ordinal);

        foreach (var key in keys)
        {
            var hadBefore = old.Properties.TryGetValue(key, out var b);
            var hasAfter = current.Properties.TryGetValue(key, out var a);

            // Numeric tolerance only when the value is a number on both sides; text is compared exactly.
            var bothNumeric = old.IsNumeric(key) && current.IsNumeric(key);
            if (hadBefore && hasAfter &&
                (bothNumeric ? ValuesEqual(b, a, options.NumericRelativeTolerance) : string.Equals(b, a, StringComparison.Ordinal)))
            {
                continue;
            }

            result.Add(new FieldChange(FieldKind.Property, key, hadBefore ? b : null, hasAfter ? a : null));
        }

        switch (old.Location, current.Location)
        {
            case (Point3 p0, Point3 p1):
                var distance = p0.DistanceTo(p1);
                if (distance > options.LocationTolerance)
                {
                    movedBy = distance;
                    result.Add(new FieldChange(FieldKind.Location, LocationKey, p0.ToString(), p1.ToString()));
                }

                break;
            case (Point3 p0, null):
                result.Add(new FieldChange(FieldKind.Location, LocationKey, p0.ToString(), null));
                break;
            case (null, Point3 p1):
                result.Add(new FieldChange(FieldKind.Location, LocationKey, null, p1.ToString()));
                break;
        }

        return result;
    }

    private static void AddIfDifferent(List<FieldChange> list, FieldKind kind, string key, string? before, string? after)
    {
        if (!string.Equals(before, after, StringComparison.Ordinal))
        {
            list.Add(new FieldChange(kind, key, before, after));
        }
    }

    /// <summary>
    /// Exact string match, or numeric match within a relative tolerance when both values parse as numbers.
    /// Only used for keys marked numeric in both snapshots (see <see cref="ElementSnapshot.NumericProperties"/>).
    /// </summary>
    internal static bool ValuesEqual(string? a, string? b, double relativeTolerance)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
            double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
            double.IsFinite(x) && double.IsFinite(y))
        {
            var scale = Math.Max(1.0, Math.Max(Math.Abs(x), Math.Abs(y)));
            return Math.Abs(x - y) <= relativeTolerance * scale;
        }

        return false;
    }

    private static DiffSummary Summarise(List<ElementChange> changes, int unchanged)
    {
        var byClass = changes
            .GroupBy(c => c.IfcClass, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => new ChangeCounts(
                    g.Count(c => c.ChangeType == ChangeType.Added),
                    g.Count(c => c.ChangeType == ChangeType.Removed),
                    g.Count(c => c.ChangeType == ChangeType.Modified)),
                StringComparer.Ordinal);

        return new DiffSummary(
            changes.Count(c => c.ChangeType == ChangeType.Added),
            changes.Count(c => c.ChangeType == ChangeType.Removed),
            changes.Count(c => c.ChangeType == ChangeType.Modified),
            unchanged,
            byClass);
    }
}

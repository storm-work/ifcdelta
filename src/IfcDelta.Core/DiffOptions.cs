namespace IfcDelta.Core;

/// <summary>Settings that control what counts as a change.</summary>
public sealed record DiffOptions
{
    public static DiffOptions Default { get; } = new();

    /// <summary>
    /// An element whose placement moved by this distance (metres) or less is not "moved".
    /// Default 1 mm: absorbs float noise from exporters without hiding real edits.
    /// </summary>
    public double LocationTolerance { get; init; } = 0.001;

    /// <summary>
    /// Relative tolerance for numeric property values (e.g. "3.0000000001" vs "3").
    /// Applies only to properties marked numeric in <see cref="ElementSnapshot.NumericProperties"/>.
    /// Two numbers are equal if |a - b| &lt;= tolerance * max(|a|, |b|, 1).
    /// </summary>
    public double NumericRelativeTolerance { get; init; } = 1e-9;

    /// <summary>
    /// Property keys to ignore entirely (exact "Set.Property" match, case-insensitive),
    /// e.g. authoring-tool timestamps that change on every export.
    /// </summary>
    public IReadOnlySet<string> IgnoredProperties { get; init; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>When true, a change in Name is reported. Default true.</summary>
    public bool CompareNames { get; init; } = true;
}

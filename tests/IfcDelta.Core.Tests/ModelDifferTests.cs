using IfcDelta.Core;

namespace IfcDelta.Core.Tests;

public class ModelDifferTests
{
    private static ElementSnapshot El(
        string id,
        string cls = "IfcWall",
        string? name = "Wall",
        string? storey = "Level 1",
        Dictionary<string, string?>? props = null,
        Point3? at = null,
        string[]? numeric = null) =>
        new(id, cls, name, storey, props ?? new Dictionary<string, string?>(), at,
            numeric is null ? null : new HashSet<string>(numeric, StringComparer.Ordinal));

    private const string LengthKey = "Qto_WallBaseQuantities.Length";

    private static Dictionary<string, string?> P(params (string Key, string? Value)[] items) =>
        items.ToDictionary(i => i.Key, i => i.Value);

    // ---------- Added / removed / unchanged ----------

    [Fact]
    public void Identical_models_produce_no_changes()
    {
        var v1 = new[] { El("A"), El("B", "IfcDoor") };
        var v2 = new[] { El("A"), El("B", "IfcDoor") };

        var result = ModelDiffer.Compare(v1, v2);

        Assert.Empty(result.Changes);
        Assert.Equal(2, result.Summary.Unchanged);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Element_only_in_new_version_is_added()
    {
        var result = ModelDiffer.Compare([El("A")], [El("A"), El("B")]);

        var change = Assert.Single(result.Changes);
        Assert.Equal(ChangeType.Added, change.ChangeType);
        Assert.Equal("B", change.GlobalId);
        Assert.Empty(change.Changes);
    }

    [Fact]
    public void Element_only_in_old_version_is_removed()
    {
        var result = ModelDiffer.Compare([El("A"), El("B")], [El("A")]);

        var change = Assert.Single(result.Changes);
        Assert.Equal(ChangeType.Removed, change.ChangeType);
        Assert.Equal("B", change.GlobalId);
    }

    [Fact]
    public void Removed_element_keeps_its_old_class_name_and_storey()
    {
        var result = ModelDiffer.Compare([El("A", "IfcDoor", "D-01", "Level 2")], []);

        var change = Assert.Single(result.Changes);
        Assert.Equal(("IfcDoor", "D-01", "Level 2"), (change.IfcClass, change.Name, change.Storey));
    }

    [Fact]
    public void Empty_inputs_produce_empty_result()
    {
        var result = ModelDiffer.Compare([], []);

        Assert.Empty(result.Changes);
        Assert.Equal(0, result.Summary.Unchanged);
    }

    [Fact]
    public void Everything_added_when_old_model_is_empty()
    {
        var result = ModelDiffer.Compare([], [El("A"), El("B")]);

        Assert.All(result.Changes, c => Assert.Equal(ChangeType.Added, c.ChangeType));
        Assert.Equal(2, result.Summary.Added);
    }

    // ---------- Attribute changes ----------

    [Fact]
    public void Name_change_is_reported()
    {
        var result = ModelDiffer.Compare([El("A", name: "W1")], [El("A", name: "W1-renamed")]);

        var field = Assert.Single(Assert.Single(result.Changes).Changes);
        Assert.Equal(new FieldChange(FieldKind.Attribute, ModelDiffer.NameKey, "W1", "W1-renamed"), field);
    }

    [Fact]
    public void Name_change_is_ignored_when_disabled()
    {
        var options = new DiffOptions { CompareNames = false };

        var result = ModelDiffer.Compare([El("A", name: "W1")], [El("A", name: "W2")], options);

        Assert.Empty(result.Changes);
    }

    [Fact]
    public void Storey_change_is_reported()
    {
        var result = ModelDiffer.Compare([El("A", storey: "Level 1")], [El("A", storey: "Level 2")]);

        var field = Assert.Single(Assert.Single(result.Changes).Changes);
        Assert.Equal(ModelDiffer.StoreyKey, field.Key);
        Assert.Equal(("Level 1", "Level 2"), (field.Before, field.After));
    }

    [Fact]
    public void Class_change_with_same_GlobalId_is_modified_not_added_and_removed()
    {
        var result = ModelDiffer.Compare([El("A", "IfcWall")], [El("A", "IfcWallStandardCase")]);

        var change = Assert.Single(result.Changes);
        Assert.Equal(ChangeType.Modified, change.ChangeType);
        Assert.Equal("IfcWallStandardCase", change.IfcClass);
        Assert.Contains(change.Changes, f => f.Key == ModelDiffer.ClassKey);
    }

    // ---------- Property changes ----------

    [Fact]
    public void Property_value_change_is_reported_with_before_and_after()
    {
        var v1 = El("A", props: P(("Pset_WallCommon.FireRating", "EI60")));
        var v2 = El("A", props: P(("Pset_WallCommon.FireRating", "EI90")));

        var field = Assert.Single(Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes).Changes);

        Assert.Equal(new FieldChange(FieldKind.Property, "Pset_WallCommon.FireRating", "EI60", "EI90"), field);
    }

    [Fact]
    public void Property_added_has_null_before()
    {
        var v2 = El("A", props: P(("Pset_WallCommon.IsExternal", "true")));

        var field = Assert.Single(Assert.Single(ModelDiffer.Compare([El("A")], [v2]).Changes).Changes);

        Assert.Null(field.Before);
        Assert.Equal("true", field.After);
    }

    [Fact]
    public void Property_removed_has_null_after()
    {
        var v1 = El("A", props: P(("Pset_WallCommon.IsExternal", "true")));

        var field = Assert.Single(Assert.Single(ModelDiffer.Compare([v1], [El("A")]).Changes).Changes);

        Assert.Equal("true", field.Before);
        Assert.Null(field.After);
    }

    [Fact]
    public void Property_going_from_value_to_null_is_a_change()
    {
        var v1 = El("A", props: P(("Pset.X", "1")));
        var v2 = El("A", props: P(("Pset.X", null)));

        var field = Assert.Single(Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes).Changes);

        Assert.Equal(("1", (string?)null), (field.Before, field.After));
    }

    [Fact]
    public void Null_to_null_property_is_not_a_change()
    {
        var v1 = El("A", props: P(("Pset.X", null)));
        var v2 = El("A", props: P(("Pset.X", null)));

        Assert.Empty(ModelDiffer.Compare([v1], [v2]).Changes);
    }

    [Fact]
    public void Numeric_noise_within_tolerance_is_ignored()
    {
        var v1 = El("A", props: P((LengthKey, "3")), numeric: [LengthKey]);
        var v2 = El("A", props: P((LengthKey, "3.0000000000001")), numeric: [LengthKey]);

        Assert.Empty(ModelDiffer.Compare([v1], [v2]).Changes);
    }

    [Fact]
    public void Numeric_change_beyond_tolerance_is_reported()
    {
        var v1 = El("A", props: P((LengthKey, "3")), numeric: [LengthKey]);
        var v2 = El("A", props: P((LengthKey, "3.5")), numeric: [LengthKey]);

        Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes);
    }

    [Theory]
    [InlineData("007", "7")]
    [InlineData("1e3", "1000")]
    [InlineData("1.0", "1")]
    public void Number_like_text_is_compared_exactly(string before, string after)
    {
        // e.g. a door number or tag: "007" → "7" is a real edit, not numeric noise
        var v1 = El("A", props: P(("Pset_DoorCommon.Reference", before)));
        var v2 = El("A", props: P(("Pset_DoorCommon.Reference", after)));

        var change = Assert.Single(Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes).Changes);
        Assert.Equal((before, after), (change.Before, change.After));
    }

    [Fact]
    public void Tolerance_applies_only_when_numeric_on_both_sides()
    {
        // v1 stored a number, v2 stored the same digits as text: a type change is a real change
        var v1 = El("A", props: P((LengthKey, "3")), numeric: [LengthKey]);
        var v2 = El("A", props: P((LengthKey, "3.0")));

        Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes);
    }

    [Fact]
    public void Non_numeric_strings_are_compared_exactly_and_case_sensitively()
    {
        var v1 = El("A", props: P(("Pset.Material", "Concrete")));
        var v2 = El("A", props: P(("Pset.Material", "concrete")));

        Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes);
    }

    [Fact]
    public void Ignored_properties_are_skipped_case_insensitively()
    {
        var options = new DiffOptions
        {
            IgnoredProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Tool.ExportTimestamp" },
        };
        var v1 = El("A", props: P(("Tool.exporttimestamp", "2026-01-01")));
        var v2 = El("A", props: P(("Tool.exporttimestamp", "2026-02-01")));

        Assert.Empty(ModelDiffer.Compare([v1], [v2], options).Changes);
    }

    [Fact]
    public void Multiple_property_changes_are_sorted_by_key()
    {
        var v1 = El("A", props: P(("Z.b", "1"), ("A.a", "1")));
        var v2 = El("A", props: P(("Z.b", "2"), ("A.a", "2")));

        var keys = Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes).Changes.Select(f => f.Key);

        Assert.Equal(["A.a", "Z.b"], keys);
    }

    // ---------- Location ----------

    [Fact]
    public void Move_beyond_tolerance_is_reported_with_distance()
    {
        var v1 = El("A", at: new Point3(0, 0, 0));
        var v2 = El("A", at: new Point3(3, 4, 0));

        var change = Assert.Single(ModelDiffer.Compare([v1], [v2]).Changes);

        Assert.Equal(5.0, change.MovedBy!.Value, precision: 9);
        Assert.Contains(change.Changes, f => f.Kind == FieldKind.Location);
    }

    [Fact]
    public void Move_within_tolerance_is_ignored()
    {
        var v1 = El("A", at: new Point3(1, 1, 1));
        var v2 = El("A", at: new Point3(1.0004, 1, 1));

        Assert.Empty(ModelDiffer.Compare([v1], [v2]).Changes);
    }

    [Fact]
    public void Custom_location_tolerance_is_respected()
    {
        var options = new DiffOptions { LocationTolerance = 0.5 };
        var v1 = El("A", at: new Point3(0, 0, 0));
        var v2 = El("A", at: new Point3(0.4, 0, 0));

        Assert.Empty(ModelDiffer.Compare([v1], [v2], options).Changes);
    }

    [Fact]
    public void Losing_a_placement_is_reported()
    {
        var change = Assert.Single(ModelDiffer.Compare([El("A", at: new Point3(1, 2, 3))], [El("A")]).Changes);

        var field = Assert.Single(change.Changes);
        Assert.Equal(FieldKind.Location, field.Kind);
        Assert.Null(field.After);
        Assert.Null(change.MovedBy);
    }

    // ---------- Identity, ordering, summary, warnings ----------

    [Fact]
    public void GlobalId_matching_is_case_sensitive()
    {
        var result = ModelDiffer.Compare([El("abc")], [El("ABC")]);

        Assert.Equal(1, result.Summary.Added);
        Assert.Equal(1, result.Summary.Removed);
    }

    [Fact]
    public void Duplicate_GlobalId_keeps_first_and_warns()
    {
        var v1 = new[] { El("A", name: "first"), El("A", name: "second") };
        var v2 = new[] { El("A", name: "first") };

        var result = ModelDiffer.Compare(v1, v2);

        Assert.Empty(result.Changes);
        Assert.Contains(result.Warnings, w => w.Contains("Duplicate GlobalId 'A'", StringComparison.Ordinal));
    }

    [Fact]
    public void Blank_GlobalId_is_skipped_with_warning()
    {
        var result = ModelDiffer.Compare([El(" ")], []);

        Assert.Empty(result.Changes);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void Output_is_sorted_by_change_type_then_class_then_GlobalId()
    {
        var v1 = new[] { El("R1", "IfcWall"), El("M1", "IfcWall", "a"), El("M2", "IfcDoor", "a") };
        var v2 = new[] { El("M1", "IfcWall", "b"), El("M2", "IfcDoor", "b"), El("Z9", "IfcWall"), El("A1", "IfcWall") };

        var order = ModelDiffer.Compare(v1, v2).Changes.Select(c => c.GlobalId);

        Assert.Equal(["A1", "Z9", "R1", "M2", "M1"], order);
    }

    [Fact]
    public void Summary_counts_overall_and_per_class()
    {
        var v1 = new[] { El("W1"), El("W2"), El("D1", "IfcDoor", "a"), El("S1", "IfcSlab") };
        var v2 = new[] { El("W1"), El("D1", "IfcDoor", "b"), El("S1", "IfcSlab"), El("D2", "IfcDoor") };

        var summary = ModelDiffer.Compare(v1, v2).Summary;

        Assert.Equal((1, 1, 1, 2), (summary.Added, summary.Removed, summary.Modified, summary.Unchanged));
        Assert.Equal(new ChangeCounts(1, 0, 1), summary.ByClass["IfcDoor"]);
        Assert.Equal(new ChangeCounts(0, 1, 0), summary.ByClass["IfcWall"]);
        Assert.False(summary.ByClass.ContainsKey("IfcSlab"));
    }

    [Fact]
    public void Result_is_independent_of_input_order()
    {
        var v1 = new[] { El("A", name: "x"), El("B"), El("C") };
        var v2 = new[] { El("D"), El("A", name: "y"), El("B") };

        var forward = ModelDiffer.Compare(v1, v2).Changes;
        var reversed = ModelDiffer.Compare(v1.Reverse(), v2.Reverse()).Changes;

        Assert.Equal(forward.Select(c => c.GlobalId), reversed.Select(c => c.GlobalId));
    }

    [Fact]
    public void Null_arguments_throw()
    {
        Assert.Throws<ArgumentNullException>(() => ModelDiffer.Compare(null!, []));
        Assert.Throws<ArgumentNullException>(() => ModelDiffer.Compare([], null!));
    }

    // ---------- ValuesEqual ----------

    [Theory]
    [InlineData("1", "1.0", true)]
    [InlineData("1e3", "1000", true)]
    [InlineData("0", "-0", true)]
    [InlineData("1", "2", false)]
    [InlineData("NaN", "NaN", true)]   // identical strings
    [InlineData("NaN", "nan", false)]  // not finite numbers: exact compare
    [InlineData("1,5", "1.5", false)]  // invariant culture only
    [InlineData(null, "1", false)]
    public void ValuesEqual_cases(string? a, string? b, bool expected) =>
        Assert.Equal(expected, ModelDiffer.ValuesEqual(a, b, 1e-9));
}

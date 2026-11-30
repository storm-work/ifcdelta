using IfcDelta.Core;

namespace IfcDelta.Ifc.Tests;

/// <summary>
/// Parses the hand-made fixtures in Fixtures/ (IFC4, millimetre units).
/// v1 → v2 changes: W1 fire rating EI60→EI90 · W2 moved +2 m in Y · S1 renamed · W3 removed · W4 added · D1 unchanged.
/// Level 2 is 3 m up and rotated 90° about Z.
/// </summary>
public class IfcModelReaderTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static readonly Lazy<IReadOnlyList<ElementSnapshot>> V1 = new(() => IfcModelReader.Read(Fixture("minimal-v1.ifc")));
    private static readonly Lazy<IReadOnlyList<ElementSnapshot>> V2 = new(() => IfcModelReader.Read(Fixture("minimal-v2.ifc")));

    private static ElementSnapshot Get(IReadOnlyList<ElementSnapshot> model, string tag) =>
        Assert.Single(model, e => e.GlobalId.StartsWith("0" + tag + "x", StringComparison.Ordinal));

    [Fact]
    public void Reads_only_building_elements()
    {
        Assert.Equal(5, V1.Value.Count);
        Assert.Equal(
            ["IfcDoor", "IfcSlab", "IfcWall"],
            V1.Value.Select(e => e.IfcClass).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Reads_GlobalId_name_and_tag()
    {
        var w1 = Get(V1.Value, "W1");

        Assert.Equal("0W1xxxxxxxxxxxxxxxxxxx", w1.GlobalId);
        Assert.Equal("Wall W1", w1.Name);
        Assert.Equal("W1", w1.Properties["Attributes.Tag"]);
    }

    [Fact]
    public void Resolves_storey_from_spatial_containment()
    {
        Assert.Equal("Level 1", Get(V1.Value, "W1").Storey);
        Assert.Equal("Level 2", Get(V1.Value, "S1").Storey);
    }

    [Fact]
    public void Reads_property_set_values_with_invariant_formatting()
    {
        var w1 = Get(V1.Value, "W1");

        Assert.Equal("EI60", w1.Properties["Pset_WallCommon.FireRating"]);
        Assert.Equal("true", w1.Properties["Pset_WallCommon.IsExternal"]);
    }

    [Fact]
    public void Reads_quantities()
    {
        Assert.Equal("5000", Get(V1.Value, "W1").Properties["Qto_WallBaseQuantities.Length"]);
    }

    [Fact]
    public void Converts_millimetre_placement_to_metres()
    {
        var w2 = Get(V1.Value, "W2").Location!.Value;

        Assert.Equal(5.0, w2.X, precision: 9);
        Assert.Equal(0.0, w2.Y, precision: 9);
    }

    [Fact]
    public void Composes_rotated_parent_placement()
    {
        // W4: local (1000, 0, 0) mm on Level 2 (z = 3000 mm, local X → world Y) ⇒ world (0, 1, 3) m
        var w4 = Get(V2.Value, "W4").Location!.Value;

        Assert.Equal(0.0, w4.X, precision: 9);
        Assert.Equal(1.0, w4.Y, precision: 9);
        Assert.Equal(3.0, w4.Z, precision: 9);
    }

    [Fact]
    public void Marks_only_real_numbers_as_numeric()
    {
        var w1 = Get(V1.Value, "W1");

        Assert.True(w1.IsNumeric("Qto_WallBaseQuantities.Length"));  // IfcQuantityLength
        Assert.False(w1.IsNumeric("Pset_WallCommon.FireRating"));    // IfcLabel
        Assert.False(w1.IsNumeric("Pset_WallCommon.IsExternal"));    // IfcBoolean
        Assert.False(w1.IsNumeric("Attributes.Tag"));                // text attribute
    }

    [Theory]
    [InlineData("schema-ifc2x3.ifc", "IfcWallStandardCase")]
    [InlineData("schema-ifc4x3.ifc", "IfcWall")]
    public void Reads_other_ifc_schemas(string file, string expectedClass)
    {
        var wall = Assert.Single(IfcModelReader.Read(Fixture(file)));

        Assert.Equal(expectedClass, wall.IfcClass);
        Assert.Equal("0W1xxxxxxxxxxxxxxxxxxx", wall.GlobalId);
        Assert.Equal("Level 1", wall.Storey);
        Assert.Equal("EI60", wall.Properties["Pset_WallCommon.FireRating"]);
        Assert.Equal(new Point3(2, 0, 0), wall.Location);  // 2000 mm → 2 m
    }

    [Fact]
    public void Missing_file_throws_FileNotFound()
    {
        Assert.Throws<FileNotFoundException>(() => IfcModelReader.Read(Fixture("does-not-exist.ifc")));
    }

    // ---------- End to end: parse both versions and diff ----------

    [Fact]
    public void Diff_of_fixtures_finds_exactly_the_scripted_changes()
    {
        var result = ModelDiffer.Compare(V1.Value, V2.Value);

        Assert.Equal((1, 1, 3, 1),
            (result.Summary.Added, result.Summary.Removed, result.Summary.Modified, result.Summary.Unchanged));
        Assert.Empty(result.Warnings);

        string Id(string tag) => "0" + tag.PadRight(21, 'x');
        Assert.Equal(ChangeType.Added, result.Changes.Single(c => c.GlobalId == Id("W4")).ChangeType);
        Assert.Equal(ChangeType.Removed, result.Changes.Single(c => c.GlobalId == Id("W3")).ChangeType);

        var w1 = result.Changes.Single(c => c.GlobalId == Id("W1"));
        Assert.Equal(new FieldChange(FieldKind.Property, "Pset_WallCommon.FireRating", "EI60", "EI90"), Assert.Single(w1.Changes));

        var w2 = result.Changes.Single(c => c.GlobalId == Id("W2"));
        Assert.Equal(2.0, w2.MovedBy!.Value, precision: 9);

        var s1 = result.Changes.Single(c => c.GlobalId == Id("S1"));
        Assert.Equal(("Slab S1", "Slab S1 renamed"), (Assert.Single(s1.Changes).Before, s1.Changes[0].After));
    }
}

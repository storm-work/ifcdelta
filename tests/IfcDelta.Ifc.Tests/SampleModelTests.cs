using IfcDelta.Core;

namespace IfcDelta.Ifc.Tests;

/// <summary>
/// Real exported models from samples/ (see samples/SOURCES.md). The v2 files are made by
/// tools/IfcDelta.SampleMaker with scripted edits; these tests prove the parser + engine find exactly those edits.
/// </summary>
public sealed class SampleModelTests
{
    private static string Sample(string path) => Path.Combine(AppContext.BaseDirectory, "Samples", path);

    private static DiffResult Diff(string folder, string name) =>
        ModelDiffer.Compare(
            IfcModelReader.Read(Sample(Path.Combine(folder, $"{name}-v1.ifc"))),
            IfcModelReader.Read(Sample(Path.Combine(folder, $"{name}-v2.ifc"))));

    private static ElementChange Change(DiffResult r, string globalId) => r.Changes.Single(c => c.GlobalId == globalId);

    [Fact]
    public void LargeBuilding_ifc2x3_revit_export_diff_matches_the_recipe()
    {
        var r = Diff("large-building", "LargeBuilding");

        Assert.Equal((1, 4, 9, 102), (r.Summary.Added, r.Summary.Removed, r.Summary.Modified, r.Summary.Unchanged));
        Assert.Empty(r.Warnings);

        var added = Change(r, "1IfcDeltaAddedWall0001");
        Assert.Equal((ChangeType.Added, "IfcWallStandardCase", "Level 1"), (added.ChangeType, added.IfcClass, added.Storey));

        Assert.Equal(ChangeType.Removed, Change(r, "2cXV28XOjE6f6irgi0COIZ").ChangeType); // door removed with its opening

        var door = Change(r, "2cXV28XOjE6f6irgi0COgC");
        Assert.Contains(new FieldChange(FieldKind.Property, "Pset_DoorCommon.FireRating", "Inside door: Fire Rating", "EI30"), door.Changes);

        // Window moved 600 mm along its wall through its host opening; nothing else on it changed.
        var window = Change(r, "2cXV28XOjE6f6irgi0CO8w");
        Assert.Equal(0.6, window.MovedBy!.Value, precision: 6);
        Assert.Equal(FieldKind.Location, Assert.Single(window.Changes).Kind);

        var glazing = Assert.Single(Change(r, "2cXV28XOjE6f6irgi0CO8m").Changes);
        Assert.Equal(("Pset_WindowCommon.ThermalTransmittance", "3.6886", "1.1"), (glazing.Key, glazing.Before, glazing.After));
    }

    [Fact]
    public void BuildingSmart_ifc4_sketchup_export_diff_matches_the_recipe()
    {
        var r = Diff("bsi-simple-scene", "Building-Architecture");

        Assert.Equal((0, 1, 3, 9), (r.Summary.Added, r.Summary.Removed, r.Summary.Modified, r.Summary.Unchanged));
        Assert.Equal(ChangeType.Removed, Change(r, "2e9pghUJbBqR4jTInsONQT").ChangeType);
        Assert.Equal(0.3, Change(r, "0Q5LjisRjDwhFSOc_WQjlF").MovedBy!.Value, precision: 6);
        Assert.Equal(2, Change(r, "3zR0BOEcLADRKln4HYporH").Changes.Count); // FireRating + AcousticRating
    }

    [Fact]
    public void A_model_diffed_with_itself_has_no_changes()
    {
        var v1 = IfcModelReader.Read(Sample(Path.Combine("large-building", "LargeBuilding-v1.ifc")));
        var r = ModelDiffer.Compare(v1, v1);
        Assert.Empty(r.Changes);
        Assert.Equal(115, r.Summary.Unchanged); // 4 removed + 9 modified + 102 unchanged
    }
}

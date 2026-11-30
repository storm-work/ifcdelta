using System.Text;
using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using IfcDelta.Api.Storage;
using IfcDelta.Core;

namespace IfcDelta.Api.Tests;

/// <summary>Tests that need no database.</summary>
public sealed class UnitTests
{
    private static readonly byte[] IfcHead = Encoding.ASCII.GetBytes("ISO-10303-21;\nHEADER;");

    [Theory]
    [InlineData("model.ifc", null)]
    [InlineData("MODEL.IFC", null)]
    [InlineData("model.ifczip", "Only .ifc")]
    [InlineData("model.txt", "Only .ifc")]
    public void Validate_checks_the_extension(string name, string? expectedError)
    {
        var error = UploadValidation.Validate(name, 100, IfcHead, maxBytes: 1000);
        if (expectedError is null)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.StartsWith(expectedError, error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Validate_checks_size_and_step_header()
    {
        Assert.Contains("empty", UploadValidation.Validate("a.ifc", 0, [], 1000), StringComparison.Ordinal);
        Assert.Contains("larger", UploadValidation.Validate("a.ifc", 2000, IfcHead, 1000), StringComparison.Ordinal);
        Assert.Contains("ISO-10303-21", UploadValidation.Validate("a.ifc", 10, "PK\u0003\u0004"u8, 1000), StringComparison.Ordinal);

        // A UTF-8 BOM and leading blank lines are tolerated.
        byte[] withBom = [0xEF, 0xBB, 0xBF, (byte)'\r', (byte)'\n', .. IfcHead];
        Assert.Null(UploadValidation.Validate("a.ifc", 100, withBom, 1000));
    }

    [Theory]
    [InlineData(@"C:\models\tower.ifc", "tower.ifc")]
    [InlineData("../../etc/passwd.ifc", "passwd.ifc")]
    [InlineData("plain.ifc", "plain.ifc")]
    public void SafeFileName_strips_directories(string input, string expected) =>
        Assert.Equal(expected, UploadValidation.SafeFileName(input));

    [Theory]
    [InlineData(null, "")]
    [InlineData("EI60", "EI60")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line1\nline2", "\"line1\nline2\"")]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("-1.5", "-1.5")]
    [InlineData("+cmd", "'+cmd")]
    public void Csv_escape_quotes_and_blocks_formula_injection(string? input, string expected) =>
        Assert.Equal(expected, CsvExport.Escape(input));

    [Fact]
    public void Csv_rows_one_per_field_change_and_one_for_added_or_removed()
    {
        var modified = new DiffItem
        {
            GlobalId = "G1",
            ChangeType = ChangeType.Modified,
            IfcClass = "IfcWall",
            MovedBy = 2.0,
            Changes =
            [
                new FieldChange(FieldKind.Property, "Pset_WallCommon.FireRating", "EI60", "EI90"),
                new FieldChange(FieldKind.Location, "Location", "(0, 0, 0)", "(2, 0, 0)"),
            ],
        };
        var added = new DiffItem { GlobalId = "G2", ChangeType = ChangeType.Added, IfcClass = "IfcDoor" };

        var rows = CsvExport.Rows(modified).Concat(CsvExport.Rows(added)).ToList();

        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(CsvExport.Header.Length, r.Length));
        Assert.Equal<IEnumerable<string?>>(["G1", "Modified", "IfcWall", null, null, "2", "Property", "Pset_WallCommon.FireRating", "EI60", "EI90"], rows[0]);
        Assert.Equal<IEnumerable<string?>>(["G2", "Added", "IfcDoor", null, null, null, null, null, null, null], rows[2]);
    }

    [Fact]
    public void Connection_string_accepts_the_neon_url_form()
    {
        var cs = ConnectionStrings.Normalize(
            "'postgresql://app_owner:p%40ss@ep-x-1.eu-central-1.aws.neon.tech/appdb?sslmode=require&channel_binding=require'");
        var b = new Npgsql.NpgsqlConnectionStringBuilder(cs);

        Assert.Equal(("ep-x-1.eu-central-1.aws.neon.tech", 5432, "appdb", "app_owner", "p@ss"),
            (b.Host, b.Port, b.Database, b.Username, b.Password));
        Assert.Equal(Npgsql.SslMode.Require, b.SslMode);
        Assert.Equal(Npgsql.ChannelBinding.Require, b.ChannelBinding);

        const string keyValue = "Host=h;Database=d;Username=u;Password=p";
        Assert.Equal(keyValue, ConnectionStrings.Normalize(keyValue));
        Assert.True(ConnectionStrings.IsMissing("Host=<host>.neon.tech"));
    }

    [Fact]
    public void EscapeLike_escapes_wildcards() =>
        Assert.Equal(@"50\%\_a\\b", ApiEndpoints.EscapeLike(@"50%_a\b"));

    [Fact]
    public void Element_row_round_trips_a_snapshot()
    {
        var snapshot = new ElementSnapshot(
            "G1", "IfcWall", "Wall", "Level 1",
            new Dictionary<string, string?> { ["Q.Length"] = "3", ["P.Note"] = null },
            new Point3(1, 2, 3),
            new HashSet<string> { "Q.Length" });

        var back = ElementRow.From(Guid.NewGuid(), snapshot).ToSnapshot();

        Assert.Equal(snapshot.Location, back.Location);
        Assert.Equal(snapshot.Properties, back.Properties);
        Assert.True(back.IsNumeric("Q.Length"));
        Assert.False(back.IsNumeric("P.Note"));
        Assert.Empty(ModelDiffer.Compare([snapshot], [back]).Changes);
    }

    [Fact]
    public void Local_file_store_refuses_keys_outside_its_root()
    {
        var store = new LocalFileStore(Path.Combine(Path.GetTempPath(), "ifcdelta-store-test"));
        Assert.Throws<ArgumentException>(() => store.GetLocalPath("../outside.ifc"));
        Assert.EndsWith("p1" + Path.DirectorySeparatorChar + "v1.ifc", store.GetLocalPath("p1/v1.ifc"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Local_file_store_saves_reads_and_deletes_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ifcdelta-store-{Guid.NewGuid():N}");
        var store = new LocalFileStore(root);
        try
        {
            await store.SaveAsync("p1/v1.ifc", new MemoryStream([1, 2, 3]), CancellationToken.None);

            await using (var stream = await store.OpenReadAsync("p1/v1.ifc", CancellationToken.None))
            {
                Assert.Equal(3, stream!.Length);
            }

            await using (var local = await store.GetLocalFileAsync("p1/v1.ifc", CancellationToken.None))
            {
                Assert.True(File.Exists(local!.Path));
            }

            Assert.True(File.Exists(store.GetLocalPath("p1/v1.ifc"))); // not a temporary copy: kept
            await store.DeleteFolderAsync("p1", CancellationToken.None);
            Assert.Null(await store.OpenReadAsync("p1/v1.ifc", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

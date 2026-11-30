using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using IfcDelta.Api.Processing;
using IfcDelta.Api.Tests.Infrastructure;

namespace IfcDelta.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class DemoSeederTests(ApiFactory factory)
{
    [DbFact]
    public async Task Empty_database_is_seeded_with_compared_sample_pairs()
    {
        var client = factory.CreateClient();

        var projects = await ApiFactory.WaitForAsync(
            () => ApiFactory.GetJsonAsync<List<ProjectDto>>(client, "/api/projects"),
            list => list.Count(p => p.Name.StartsWith("Sample:", StringComparison.Ordinal)) == 2);
        var office = projects.Single(p => p.Name == "Sample: office building (Revit, IFC2x3)");

        var run = await ApiFactory.WaitForAsync(
            async () => (await ApiFactory.GetJsonAsync<List<DiffRunDto>>(client, $"/api/projects/{office.Id}/diffs")).SingleOrDefault(),
            r => r is { Status: DiffStatus.Ready or DiffStatus.Failed },
            timeoutSeconds: 120);

        // Same numbers as SampleModelTests: the seeded demo shows the scripted edits.
        Assert.Equal((DiffStatus.Ready, 1, 4, 9, 102), (run!.Status, run.Added, run.Removed, run.Modified, run.Unchanged));
    }

    [Fact]
    public void Finds_v1_v2_pairs_and_ignores_incomplete_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"seed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "b-pair"));
        Directory.CreateDirectory(Path.Combine(root, "a-only-v1"));
        File.WriteAllText(Path.Combine(root, "b-pair", "M-v1.ifc"), "");
        File.WriteAllText(Path.Combine(root, "b-pair", "M-v2.ifc"), "");
        File.WriteAllText(Path.Combine(root, "a-only-v1", "X-v1.ifc"), "");
        try
        {
            var pair = Assert.Single(DemoSeeder.FindPairs(root));
            Assert.Equal("b-pair", pair.Folder);
            Assert.EndsWith("M-v2.ifc", pair.V2, StringComparison.Ordinal);
            Assert.Empty(DemoSeeder.FindPairs(Path.Combine(root, "missing")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

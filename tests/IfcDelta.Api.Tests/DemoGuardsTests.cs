using System.Net;
using System.Net.Http.Json;
using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using IfcDelta.Api.Processing;
using IfcDelta.Api.Storage;
using IfcDelta.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IfcDelta.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class DemoGuardsTests(ApiFactory factory)
{
    [DbFact]
    public async Task Writes_are_rate_limited_per_client_when_configured()
    {
        // A second host on the same test database with a tiny limit (and no seeding, which the main host does).
        using var limited = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Demo:WritesPerHour", "2");
            b.UseSetting("Demo:SeedSamples", "false");
        });
        var client = limited.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            (await client.PostAsJsonAsync("/api/projects", new { name = $"limited {i}" })).EnsureSuccessStatusCode();
        }

        var third = await client.PostAsJsonAsync("/api/projects", new { name = "limited 3" });
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        var problem = await third.Content.ReadFromJsonAsync<ProblemDetails>(ApiFactory.Json);
        Assert.Contains("2 uploads, projects or comparisons per hour", problem!.Detail, StringComparison.Ordinal);

        // Reads are never limited.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/projects")).StatusCode);
    }

    [DbFact]
    public async Task Info_reports_demo_mode_and_limits()
    {
        var info = await ApiFactory.GetJsonAsync<ApiInfoDto>(factory.CreateClient(), "/api/info");
        Assert.Equal(new ApiInfoDto(Demo: true, UploadRetentionHours: null, WritesPerHour: null, MaxUploadMb: 50), info);
    }

    [DbFact]
    public async Task Cleanup_deletes_expired_uploads_with_their_diffs_and_files_but_keeps_samples()
    {
        var client = factory.CreateClient();
        var project = await factory.CreateProjectAsync(client, "expired upload");
        var v1 = await ApiFactory.UploadReadyAsync(client, project.Id, "minimal-v1.ifc", "v1");
        var v2 = await ApiFactory.UploadReadyAsync(client, project.Id, "minimal-v2.ifc", "v2");
        (await client.PostAsJsonAsync($"/api/projects/{project.Id}/diffs", new CreateDiffRequest(v1.Id, v2.Id))).EnsureSuccessStatusCode();

        var key = $"{project.Id}/{v1.Id}.ifc";
        Assert.True(await FileExistsAsync(key));

        var sampleId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Projects.FindAsync(project.Id))!.CreatedAt = DateTimeOffset.UtcNow.AddHours(-30);
            db.Projects.Add(new Project { Id = sampleId, Name = "old sample", CreatedAt = DateTimeOffset.UtcNow.AddDays(-30), IsSample = true });
            await db.SaveChangesAsync();
        }

        var cleanup = new DemoCleanup(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new DemoOptions { DeleteUploadsAfterHours = 24 }),
            TimeProvider.System,
            NullLogger<DemoCleanup>.Instance);
        await cleanup.CleanupAsync(CancellationToken.None);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{project.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/versions/{v1.Id}")).StatusCode);
        Assert.False(await FileExistsAsync(key));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/projects/{sampleId}")).StatusCode);
    }

    private async Task<bool> FileExistsAsync(string key)
    {
        using var scope = factory.Services.CreateScope();
        await using var stream = await scope.ServiceProvider.GetRequiredService<IFileStore>().OpenReadAsync(key, CancellationToken.None);
        return stream is not null;
    }

    [DbFact]
    public async Task Database_file_store_round_trips_and_deletes_by_folder()
    {
        using var scope = factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IFileStore>();
        Assert.IsType<DbFileStore>(store);
        var folder = Guid.NewGuid().ToString();
        byte[] content = [1, 2, 3, 4];

        await store.SaveAsync($"{folder}/a.ifc", new MemoryStream(content), CancellationToken.None);
        await store.SaveAsync($"{folder}/a.ifc", new MemoryStream([9, 9]), CancellationToken.None); // overwrite
        await store.SaveAsync($"{folder}x/b.ifc", new MemoryStream(content), CancellationToken.None); // similar prefix

        await using (var local = await store.GetLocalFileAsync($"{folder}/a.ifc", CancellationToken.None))
        {
            Assert.Equal([9, 9], await File.ReadAllBytesAsync(local!.Path));
            var path = local.Path;
            await local.DisposeAsync();
            Assert.False(File.Exists(path)); // temporary copy removed
        }

        await store.DeleteFolderAsync(folder, CancellationToken.None);
        Assert.Null(await store.OpenReadAsync($"{folder}/a.ifc", CancellationToken.None));
        Assert.NotNull(await store.OpenReadAsync($"{folder}x/b.ifc", CancellationToken.None)); // other folder untouched
        Assert.Null(await store.GetLocalFileAsync("missing/none.ifc", CancellationToken.None));
    }

    [Theory]
    [InlineData("", "10.0.0.1", "10.0.0.1")]
    [InlineData("203.0.113.7", "10.0.0.1", "203.0.113.7")]
    [InlineData("1.1.1.1, 203.0.113.7", "10.0.0.1", "203.0.113.7")] // a spoofed first entry is ignored
    public void Client_key_uses_the_proxy_added_address(string forwardedFor, string remote, string expected)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        if (forwardedFor.Length > 0)
        {
            ctx.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        Assert.Equal(expected, DemoGuards.ClientKey(ctx));
    }
}

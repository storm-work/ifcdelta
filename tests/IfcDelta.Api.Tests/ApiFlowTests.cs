using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using IfcDelta.Api.Processing;
using IfcDelta.Api.Tests.Infrastructure;
using IfcDelta.Core;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace IfcDelta.Api.Tests;

/// <summary>End-to-end tests through HTTP, the background worker, EF Core/PostgreSQL and SignalR.</summary>
[Collection(ApiCollection.Name)]
public sealed class ApiFlowTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = ApiFactory.Json;

    private static string Id(string tag) => "0" + tag.PadRight(21, 'x'); // GlobalIds in the fixtures

    [DbFact]
    public async Task Upload_parse_diff_and_query_the_fixture_pair()
    {
        var client = factory.CreateClient();
        var project = await factory.CreateProjectAsync(client);

        var v1 = await ApiFactory.UploadReadyAsync(client, project.Id, "minimal-v1.ifc", "v1");
        var v2 = await ApiFactory.UploadReadyAsync(client, project.Id, "minimal-v2.ifc", "v2");
        Assert.Equal((VersionStatus.Ready, 5), (v1.Status, v1.ElementCount));
        Assert.Equal((VersionStatus.Ready, 5), (v2.Status, v2.ElementCount));

        // Create the diff and wait for the worker.
        var created = await client.PostAsJsonAsync($"/api/projects/{project.Id}/diffs", new CreateDiffRequest(v1.Id, v2.Id));
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        var run = (await created.Content.ReadFromJsonAsync<DiffRunDto>(Json))!;
        var summary = await ApiFactory.WaitForAsync(
            () => ApiFactory.GetJsonAsync<DiffSummaryDto>(client, $"/api/diffs/{run.Id}"),
            s => s.Run.Status is DiffStatus.Ready or DiffStatus.Failed);

        // Same numbers as the parser-level end-to-end test in IfcDelta.Ifc.Tests.
        Assert.Equal((DiffStatus.Ready, 1, 1, 3, 1),
            (summary.Run.Status, summary.Run.Added, summary.Run.Removed, summary.Run.Modified, summary.Run.Unchanged));
        Assert.Equal(5, summary.ByClass.Sum(c => c.Added + c.Removed + c.Modified));

        // Asking for the same pair again reuses the run.
        var again = await client.PostAsJsonAsync($"/api/projects/{project.Id}/diffs", new CreateDiffRequest(v1.Id, v2.Id));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(run.Id, (await again.Content.ReadFromJsonAsync<DiffRunDto>(Json))!.Id);

        // Filters and search.
        var modified = await ApiFactory.GetJsonAsync<PagedResult<DiffItemDto>>(client, $"/api/diffs/{run.Id}/items?type=modified");
        Assert.Equal(3, modified.Total);
        Assert.All(modified.Items, i => Assert.Equal(ChangeType.Modified, i.ChangeType));

        var search = await ApiFactory.GetJsonAsync<PagedResult<DiffItemDto>>(client, $"/api/diffs/{run.Id}/items?q=w1");
        Assert.Equal(Id("W1"), Assert.Single(search.Items).GlobalId);

        var page = await ApiFactory.GetJsonAsync<PagedResult<DiffItemDto>>(client, $"/api/diffs/{run.Id}/items?pageSize=2&page=3");
        Assert.Equal((5, 1), (page.Total, page.Items.Count));

        // Unpaged change map for the 3D viewer.
        var map = await ApiFactory.GetJsonAsync<List<ChangeMapEntry>>(client, $"/api/diffs/{run.Id}/changes");
        Assert.Equal(5, map.Count);
        Assert.Contains(new ChangeMapEntry(Id("W4"), ChangeType.Added), map);

        // Before/after detail.
        var detail = await ApiFactory.GetJsonAsync<ElementDetailDto>(client, $"/api/diffs/{run.Id}/items/{Id("W1")}");
        Assert.Equal("EI60", detail.Before!.Properties["Pset_WallCommon.FireRating"]);
        Assert.Equal("EI90", detail.After!.Properties["Pset_WallCommon.FireRating"]);

        var added = await ApiFactory.GetJsonAsync<ElementDetailDto>(client, $"/api/diffs/{run.Id}/items/{Id("W4")}");
        Assert.Equal((ChangeType.Added, true, false), (added.Item.ChangeType, added.Before is null, added.After is null));

        // Exports.
        var csv = await client.GetStringAsync($"/api/diffs/{run.Id}/export?format=csv");
        Assert.StartsWith("GlobalId,ChangeType,IfcClass", csv.TrimStart('﻿'), StringComparison.Ordinal);
        Assert.Contains("Property,Pset_WallCommon.FireRating,EI60,EI90", csv, StringComparison.Ordinal);

        using var report = JsonDocument.Parse(await client.GetStringAsync($"/api/diffs/{run.Id}/export?format=json"));
        Assert.Equal(5, report.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(1, report.RootElement.GetProperty("run").GetProperty("added").GetInt32());

        // Raw file for the 3D viewer.
        var bytes = await client.GetByteArrayAsync($"/api/versions/{v2.Id}/file");
        Assert.StartsWith("ISO-10303-21", Encoding.ASCII.GetString(bytes, 0, 12), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Upload_rejects_files_that_are_not_ifc()
    {
        var client = factory.CreateClient();
        var project = await factory.CreateProjectAsync(client);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ifc");
        await File.WriteAllTextAsync(path, "hello, not a STEP file");
        try
        {
            var response = await ApiFactory.UploadAsync(client, project.Id, path);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
            Assert.Contains("ISO-10303-21", problem!.Detail, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [DbFact]
    public async Task Unknown_ids_return_404_and_bad_diff_requests_return_400()
    {
        var client = factory.CreateClient();
        var missing = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{missing}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{missing}/versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ApiFactory.UploadAsync(client, missing, ApiFactory.Fixture("minimal-v1.ifc"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/diffs/{missing}")).StatusCode);

        var project = await factory.CreateProjectAsync(client);
        var v1 = await ApiFactory.UploadReadyAsync(client, project.Id, "minimal-v1.ifc", "v1");

        var same = await client.PostAsJsonAsync($"/api/projects/{project.Id}/diffs", new CreateDiffRequest(v1.Id, v1.Id));
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);

        var foreign = await client.PostAsJsonAsync($"/api/projects/{project.Id}/diffs", new CreateDiffRequest(v1.Id, missing));
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);

        var blankName = await client.PostAsJsonAsync("/api/projects", new { name = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, blankName.StatusCode);
    }

    [DbFact]
    public async Task SignalR_pushes_parse_progress_to_watchers_of_the_project()
    {
        var client = factory.CreateClient();
        var project = await factory.CreateProjectAsync(client);

        var events = new ConcurrentQueue<ProgressEvent>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, ProgressHub.Path.TrimStart('/')), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling; // TestServer has no WebSockets over HttpClient
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        hub.On<ProgressEvent>(ProgressHub.Method, e =>
        {
            events.Enqueue(e);
            if (e is { Kind: "version", Status: nameof(VersionStatus.Ready) })
            {
                ready.TrySetResult();
            }
        });
        await hub.StartAsync();
        await hub.InvokeAsync(nameof(ProgressHub.Watch), project.Id);

        var upload = await ApiFactory.UploadAsync(client, project.Id, ApiFactory.Fixture("minimal-v1.ifc"));
        upload.EnsureSuccessStatusCode();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));

        var statuses = events.Where(e => e.Kind == "version").Select(e => e.Status).ToList();
        Assert.Equal(nameof(VersionStatus.Parsing), statuses[0]);
        Assert.Equal(nameof(VersionStatus.Ready), statuses[^1]);
        Assert.All(events, e => Assert.Equal(project.Id, e.ProjectId));
    }

    [DbFact]
    public async Task Worker_requeues_unfinished_versions_on_start_up()
    {
        // Simulates a crash: a version row left in "Uploaded" with nothing in the queue.
        var client = factory.CreateClient();
        var project = await factory.CreateProjectAsync(client);
        var uploaded = await ApiFactory.UploadReadyAsync(client, project.Id, "minimal-v1.ifc", "v1");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Versions.FindAsync(uploaded.Id);
            row!.Status = VersionStatus.Uploaded;
            await db.SaveChangesAsync();
        }

        var worker = factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<ProcessingWorker>().Single();
        await worker.StopAsync(CancellationToken.None);
        await worker.StartAsync(CancellationToken.None);

        var after = await ApiFactory.WaitForAsync(
            () => ApiFactory.GetJsonAsync<VersionDto>(client, $"/api/versions/{uploaded.Id}"),
            v => v.Status == VersionStatus.Ready);
        Assert.Equal(5, after.ElementCount);
    }
}

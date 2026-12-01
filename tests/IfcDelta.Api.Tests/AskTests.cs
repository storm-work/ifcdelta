using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using IfcDelta.Api.Ai;
using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using IfcDelta.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IfcDelta.Api.Tests;

/// <summary>"Ask the diff": the tools against the seeded LargeBuilding sample, and the loop/endpoint with a scripted model.</summary>
[Collection(ApiCollection.Name)]
public sealed class AskTests(ApiFactory factory)
{
    private const string AddedWall = "1IfcDeltaAddedWall0001";

    // ---------- tools ----------

    [DbFact]
    public async Task Summary_reports_the_counts_and_storeys()
    {
        var json = await ToolAsync("get_diff_summary");
        Assert.Equal((1, 4, 9, 102), (json.GetProperty("counts").GetProperty("added").GetInt32(), json.GetProperty("counts").GetProperty("removed").GetInt32(),
            json.GetProperty("counts").GetProperty("modified").GetInt32(), json.GetProperty("counts").GetProperty("unchanged").GetInt32()));
        Assert.NotEmpty(json.GetProperty("byStorey").EnumerateArray());
        Assert.Equal("v1", json.GetProperty("from").GetProperty("label").GetString());
    }

    [DbFact]
    public async Task Find_by_changed_field_returns_the_values()
    {
        var json = await ToolAsync("find_changes", new() { ["changedField"] = "FireRating" });

        Assert.Equal(3, json.GetProperty("total").GetInt32());
        foreach (var item in json.GetProperty("items").EnumerateArray())
        {
            Assert.StartsWith("IfcDoor", item.GetProperty("ifcClass").GetString(), StringComparison.Ordinal);
            Assert.Equal("EI30", item.GetProperty("matching")[0].GetProperty("after").GetString());
        }
    }

    [DbFact]
    public async Task Find_filters_by_property_value_class_prefix_and_change_type()
    {
        var withEi60 = await ToolAsync("find_changes", new() { ["property"] = "FireRating", ["value"] = "ei60" });
        Assert.Contains(withEi60.GetProperty("items").EnumerateArray(), i => i.GetProperty("globalId").GetString() == AddedWall);

        var removedDoors = await ToolAsync("find_changes", new() { ["ifcClass"] = "door", ["changeType"] = "removed" });
        Assert.Equal(1, removedDoors.GetProperty("total").GetInt32());

        var page = await ToolAsync("find_changes", new() { ["limit"] = 2 });
        Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        Assert.True(page.GetProperty("truncated").GetBoolean());
    }

    [DbFact]
    public async Task Count_groups_by_change_type()
    {
        var json = await ToolAsync("count_changes", new() { ["groupBy"] = "changeType" });
        var groups = json.GetProperty("groups").EnumerateArray().ToDictionary(g => g.GetProperty("key").GetString()!, g => g.GetProperty("count").GetInt32());
        Assert.Equal(new Dictionary<string, int> { ["Modified"] = 9, ["Removed"] = 4, ["Added"] = 1 }, groups);
    }

    [DbFact]
    public async Task Element_changes_show_before_and_after_and_explain_unchanged_or_unknown_ids()
    {
        var windows = await ToolAsync("find_changes", new() { ["changedField"] = "ThermalTransmittance" });
        var windowId = windows.GetProperty("items")[0].GetProperty("globalId").GetString()!;

        var window = await ToolAsync("get_element_changes", new() { ["globalId"] = windowId });
        var change = window.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString()!.Contains("ThermalTransmittance", StringComparison.Ordinal));
        Assert.Equal("1.1", change.GetProperty("after").GetString());
        Assert.Equal(3, window.GetProperty("locationAfterM").GetArrayLength());
        Assert.False(window.TryGetProperty("properties", out _)); // modified: the changes say it all

        // Added: no field changes, so its properties are shown (found by the eval set: "what fire rating does the new wall have?").
        var added = await ToolAsync("get_element_changes", new() { ["globalId"] = "1IfcDeltaAddedWall0001" });
        Assert.Contains(added.GetProperty("properties").EnumerateArray(),
            p => p.GetProperty("field").GetString() == "Pset_WallCommon.FireRating" && p.GetProperty("value").GetString() == "EI60");

        var (run, db, scope) = await SampleRunAsync();
        using (scope)
        {
            var changed = db.DiffItems.Where(i => i.DiffRunId == run.Id).Select(i => i.GlobalId);
            var unchangedId = await db.Elements.Where(e => e.VersionId == run.ToVersionId && !changed.Contains(e.GlobalId)).Select(e => e.GlobalId).FirstAsync();
            var unchanged = await ToolAsync("get_element_changes", new() { ["globalId"] = unchangedId });
            Assert.False(unchanged.GetProperty("changed").GetBoolean());
        }

        var unknown = await ToolAsync("get_element_changes", new() { ["globalId"] = "0000000000000000000000" });
        Assert.Contains("No element", unknown.GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Bad_arguments_and_unknown_tools_become_errors_for_the_model()
    {
        Assert.Contains("must be one of", (await ToolAsync("find_changes", new() { ["changeType"] = "Deleted" })).GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Contains("needs 'property'", (await ToolAsync("find_changes", new() { ["value"] = "EI60" })).GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Contains("required", (await ToolAsync("count_changes")).GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Contains("Unknown tool", (await ToolAsync("drop_table")).GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Contains("longer than", (await ToolAsync("find_changes", new() { ["text"] = new string('x', 500) })).GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    // ---------- loop and endpoint (scripted model) ----------

    [DbFact]
    public async Task Answer_links_only_ids_the_tools_returned()
    {
        string? realId = null;
        var model = new FakeChatClient()
            .ThenCall("find_changes", new() { ["changedField"] = "FireRating" })
            .Then(messages =>
            {
                var result = JsonDocument.Parse(FakeChatClient.LastToolResults(messages).Single()).RootElement;
                realId = result.GetProperty("items")[0].GetProperty("globalId").GetString();
                return FakeChatClient.Text($"Three doors changed, e.g. **{realId}**. Also 3ZZZZZZZZZZZZZZZZZZZZZ (made up).");
            });
        using var ai = factory.Ai.Use(model);

        var (response, answer) = await AskAsync("Which doors changed their fire rating?");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([realId!], answer!.Elements);
        Assert.DoesNotContain("**", answer.Answer, StringComparison.Ordinal);
        var tool = Assert.Single(answer.Tools);
        Assert.Equal(("find_changes", "3 match(es), showing 3"), (tool.Name, tool.Summary));
        Assert.Equal("a/model-a", answer.Model);

        // The model got the system prompt with the diff context, and the tool result in the second call.
        var first = model.Calls[0].Messages;
        Assert.Contains("1 added, 4 removed, 9 modified", first[0].Text, StringComparison.Ordinal);
        Assert.Contains("EI30", FakeChatClient.LastToolResults(model.Calls[1].Messages).Single(), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Busy_provider_falls_through_to_the_next_one()
    {
        var busy = new FakeChatClient().ThenThrow(new HttpRequestException("rate limited", null, HttpStatusCode.TooManyRequests));
        var spare = new FakeChatClient().ThenText("Nothing else changed.");
        using var ai = factory.Ai.Use(busy, spare);

        var (_, answer) = await AskAsync("Anything else?");

        Assert.Equal(("Nothing else changed.", "b/model-b"), (answer!.Answer, answer.Model));
    }

    [DbFact]
    public async Task All_providers_busy_returns_503_with_retry_after()
    {
        using var ai = factory.Ai.Use(
            new FakeChatClient().ThenThrow(new HttpRequestException("busy", null, HttpStatusCode.TooManyRequests)),
            new FakeChatClient().ThenThrow(new HttpRequestException("down", null, HttpStatusCode.BadGateway)));

        var (response, _) = await AskAsync("Hello?");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
    }

    [DbFact]
    public async Task Tool_rounds_are_capped_and_the_last_call_must_answer()
    {
        var model = new FakeChatClient { Otherwise = _ => FakeChatClient.Call("get_diff_summary") };
        using var ai = factory.Ai.Use(model);

        var (_, answer) = await AskAsync("Loop forever");

        var rounds = factory.Services.GetRequiredService<IOptions<AiOptions>>().Value.MaxToolRounds;
        Assert.Equal(rounds + 1, model.Calls.Count);
        Assert.Equal(ChatToolMode.None, model.Calls[^1].Options!.ToolMode);
        Assert.Equal(rounds, answer!.Tools.Count);
        Assert.Contains("step limit", answer.Answer, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Requests_are_validated()
    {
        var client = factory.CreateClient();
        var diffId = await SampleDiffIdAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync($"/api/diffs/{diffId}/ask", new { question = "No AI configured?" })).StatusCode);

        using var ai = factory.Ai.Use(new FakeChatClient());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/diffs/{diffId}/ask", new { question = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/diffs/{diffId}/ask", new { question = new string('?', 501) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/diffs/{Guid.NewGuid()}/ask", new { question = "Hi" })).StatusCode);

        var info = await ApiFactory.GetJsonAsync<ApiInfoDto>(client, "/api/info");
        Assert.True(info.Ai);
    }

    [DbFact]
    public async Task Questions_are_rate_limited_per_client_when_configured()
    {
        var diffId = await SampleDiffIdAsync();
        using var limited = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Demo:AsksPerHour", "1");
            b.UseSetting("Demo:SeedSamples", "false");
        });
        using var ai = factory.Ai.Use(new FakeChatClient().ThenText("One answer."));
        var client = limited.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/diffs/{diffId}/ask", new { question = "First" })).StatusCode);
        var second = await client.PostAsJsonAsync($"/api/diffs/{diffId}/ask", new { question = "Second" });

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        var problem = await second.Content.ReadFromJsonAsync<ProblemDetails>(ApiFactory.Json);
        Assert.Contains("1 AI questions per hour", problem!.Detail, StringComparison.Ordinal);
    }

    // ---------- no database ----------

    [Fact]
    public void Daily_quota_resets_at_utc_midnight()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 23, 59, 0, TimeSpan.Zero));
        var quota = new AskQuota(clock, Options.Create(new AiOptions { DailyQuestionLimit = 2 }));

        Assert.Equal((true, true, false), (quota.TryTake(), quota.TryTake(), quota.TryTake()));
        Assert.Equal(60, quota.SecondsUntilReset());

        clock.Now = clock.Now.AddMinutes(2);
        Assert.True(quota.TryTake());
    }

    [Fact]
    public void Answers_are_cleaned_and_only_returned_ids_are_linked()
    {
        Assert.Equal("Door 2cXV28XOjE6f6irgi0COgC: EI30 - fire-rated\n- next", AskService.CleanAnswer("Door **2cXV28XOjE6f6irgi0COgC**: __EI30__ - fire‑rated  \n- next "));

        var seen = new HashSet<string> { "2cXV28XOjE6f6irgi0COgC" };
        Assert.Equal(["2cXV28XOjE6f6irgi0COgC"], AskService.LinkedElements("2cXV28XOjE6f6irgi0COgC and 2cXV28XOjE6f6irgi0COgX, again 2cXV28XOjE6f6irgi0COgC", seen));
        Assert.Empty(AskService.LinkedElements("x2cXV28XOjE6f6irgi0COgC is longer", seen));
    }

    [Fact]
    public void Tool_arguments_accept_json_values()
    {
        using var doc = JsonDocument.Parse("""{ "limit": 7.0, "groupBy": "IFCCLASS", "text": " door ", "none": null }""");
        var args = new ToolArgs(doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone()));

        Assert.Equal(7, args.Int("limit", 1, 25, 10));
        Assert.Equal("ifcClass", args.Choice("groupBy", ["changeType", "ifcClass"]));
        Assert.Equal("door", args.Str("text"));
        Assert.Null(args.Str("none"));
        Assert.Equal(25, new ToolArgs(new Dictionary<string, object?> { ["limit"] = 999 }).Int("limit", 1, 25, 10));
    }

    [Fact]
    public void Only_rate_limits_timeouts_and_server_errors_fall_through()
    {
        Assert.True(AskService.IsTransient(new HttpRequestException("x", null, HttpStatusCode.TooManyRequests), CancellationToken.None));
        Assert.True(AskService.IsTransient(new HttpRequestException("network down"), CancellationToken.None));
        Assert.True(AskService.IsTransient(new TaskCanceledException(), CancellationToken.None));
        Assert.False(AskService.IsTransient(new HttpRequestException("x", null, HttpStatusCode.Unauthorized), CancellationToken.None));
        Assert.False(AskService.IsTransient(new InvalidOperationException(), CancellationToken.None));
        Assert.False(AskService.IsTransient(new OperationCanceledException(), new CancellationToken(canceled: true)));
        Assert.True(AskService.IsRejectedToolCall(400, "HTTP 400 (invalid_request_error: tool_use_failed)"));
        Assert.False(AskService.IsRejectedToolCall(400, "HTTP 400 (invalid_request_error: context_length_exceeded)"));
    }

    [DbFact]
    public async Task An_empty_search_hints_how_to_widen_it()
    {
        var none = await ToolAsync("find_changes", new() { ["ifcClass"] = "IfcDoor", ["text"] = "no such door name" });

        Assert.Equal(0, none.GetProperty("total").GetInt32());
        Assert.Contains("shorter word", none.GetProperty("hint").GetString(), StringComparison.Ordinal);
        Assert.False((await ToolAsync("find_changes", new() { ["ifcClass"] = "IfcDoor" })).TryGetProperty("hint", out _));
    }

    [DbFact]
    public async Task Provider_errors_become_502_not_500()
    {
        using var ai = factory.Ai.Use(new FakeChatClient().ThenThrow(new HttpRequestException("bad key", null, HttpStatusCode.Unauthorized)));

        var (response, _) = await AskAsync("Hello?");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    // ---------- helpers ----------

    private async Task<Guid> SampleDiffIdAsync()
    {
        var client = factory.CreateClient();
        var projects = await ApiFactory.WaitForAsync(
            () => ApiFactory.GetJsonAsync<List<ProjectDto>>(client, "/api/projects"),
            list => list.Any(p => p.Name == "Sample: office building (Revit, IFC2x3)"));
        var office = projects.Single(p => p.Name == "Sample: office building (Revit, IFC2x3)");
        var run = await ApiFactory.WaitForAsync(
            async () => (await ApiFactory.GetJsonAsync<List<DiffRunDto>>(client, $"/api/projects/{office.Id}/diffs")).SingleOrDefault(),
            r => r is { Status: DiffStatus.Ready },
            timeoutSeconds: 120);
        return run!.Id;
    }

    private async Task<(DiffRun Run, AppDbContext Db, IServiceScope Scope)> SampleRunAsync()
    {
        var id = await SampleDiffIdAsync();
        var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.DiffRuns.AsNoTracking().SingleAsync(r => r.Id == id), db, scope);
    }

    private async Task<JsonElement> ToolAsync(string name, Dictionary<string, object?>? args = null)
    {
        var (run, db, scope) = await SampleRunAsync();
        using (scope)
        {
            var outcome = await new DiffTools(db, run).InvokeAsync(name, args, CancellationToken.None);
            Assert.True(outcome.Json.Length <= DiffTools.MaxResultChars);
            return JsonDocument.Parse(outcome.Json).RootElement.Clone();
        }
    }

    private async Task<(HttpResponseMessage Response, AskResponse? Answer)> AskAsync(string question)
    {
        var diffId = await SampleDiffIdAsync();
        var response = await factory.CreateClient().PostAsJsonAsync($"/api/diffs/{diffId}/ask", new { question });
        return (response, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<AskResponse>(ApiFactory.Json) : null);
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}

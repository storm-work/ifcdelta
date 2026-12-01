// Eval runner for "ask the diff" (docs/DESIGN.md, ADR 0004). Run by hand against a LOCAL API that has an AI key:
//   dotnet run --project src/IfcDelta.Api            (terminal 1)
//   dotnet run --project tools/IfcDelta.Evals        (terminal 2)
// Options: --api <url> (default http://localhost:5297) · --set <json> · --out <dir> · --tpm <tokens/min> · --only <id,id>
//          --allow-remote (the public demo has a small shared AI quota: don't spend it on evals)
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using IfcDelta.Evals;

var opts = Options.Parse(args);
var root = Options.FindRepoRoot();
var setPath = Path.GetFullPath(opts.Set ?? Path.Combine(root, "evals", "ask-the-diff.json"));
var outDir = Path.GetFullPath(opts.Out ?? Path.Combine(root, "evals", "results"));
var set = EvalSet.Load(setPath);
var questions = opts.Only.Count == 0 ? set.Questions : set.Questions.Where(q => opts.Only.Contains(q.Id)).ToList();

if (!opts.AllowRemote && !opts.Api.IsLoopback)
{
    Console.Error.WriteLine($"Refusing to run against {opts.Api}: evals spend the AI quota. Use a local API, or --allow-remote if you really mean it.");
    return 2;
}

using var http = new HttpClient { BaseAddress = opts.Api, Timeout = TimeSpan.FromMinutes(3) };
var info = await http.GetFromJsonAsync<JsonElement>("/api/info", EvalSet.Json);
if (!info.TryGetProperty("ai", out var ai) || !ai.GetBoolean())
{
    Console.Error.WriteLine("The API reports ai: false. Put GROQ_API_KEY in .env and restart the API.");
    return 2;
}

var commit = info.TryGetProperty("commit", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
Console.WriteLine($"API {opts.Api} · {questions.Count} question(s) from {Path.GetRelativePath(root, setPath)}");

// ---------- Setup: one project per sample pair, reused across runs ----------
var diffIds = new Dictionary<string, Guid>();
foreach (var key in questions.Select(q => q.Diff).Distinct())
{
    diffIds[key] = await Setup.DiffForAsync(http, root, key, set.Diffs[key]);
    Console.WriteLine($"  {key}: diff {diffIds[key]}");
}

// ---------- Ask ----------
var pacer = new Pacer(opts.TokensPerMinute);
var results = new List<Result>();
foreach (var (q, i) in questions.Select((q, i) => (q, i + 1)))
{
    await pacer.WaitAsync();
    Console.Write($"[{i}/{questions.Count}] {q.Id}: ");
    var r = await Asker.AskAsync(http, diffIds[q.Diff], q);
    pacer.Spent(r.Reply?.Tokens ?? 0);
    results.Add(r);
    Console.WriteLine(r.Passed ? $"pass ({r.Seconds:0.0} s, {r.Reply?.Tokens} tokens)" : $"FAIL: {string.Join("; ", r.Failures)}");
}

// ---------- Report ----------
Directory.CreateDirectory(outDir);
var report = Report.Write(results, opts.Api, commit, Path.GetRelativePath(root, setPath).Replace('\\', '/'));
var file = Path.Combine(outDir, $"{DateTime.UtcNow:yyyy-MM-dd}-{Report.ModelSlug(results)}.md");
await File.WriteAllTextAsync(file, report.Text, new UTF8Encoding(false));
Console.WriteLine();
Console.WriteLine(report.Headline);
Console.WriteLine($"Report: {Path.GetRelativePath(root, file)}");
return 0;

internal sealed record Options(Uri Api, string? Set, string? Out, int TokensPerMinute, HashSet<string> Only, bool AllowRemote)
{
    public static Options Parse(string[] args)
    {
        string? Value(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        return new Options(
            new Uri(Value("--api") ?? "http://localhost:5297"),
            Value("--set"),
            Value("--out"),
            int.Parse(Value("--tpm") ?? "7000", CultureInfo.InvariantCulture),
            (Value("--only") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(),
            args.Contains("--allow-remote"));
    }

    public static string FindRepoRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "IfcDelta.slnx")))
                {
                    return dir.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Run from inside the IfcDelta repository.");
    }
}

internal static class Setup
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

    /// <summary>The ready diff of project "Evals: {key}", creating the project, uploads and diff the first time.</summary>
    public static async Task<Guid> DiffForAsync(HttpClient http, string root, string key, SamplePair pair)
    {
        var name = $"Evals: {key}";
        var projects = await http.GetFromJsonAsync<List<Ref>>("/api/projects", EvalSet.Json) ?? [];
        var existing = projects.FirstOrDefault(p => p.Name == name);
        if (existing is not null)
        {
            var diffs = await http.GetFromJsonAsync<List<Ref>>($"/api/projects/{existing.Id}/diffs", EvalSet.Json) ?? [];
            var ready = diffs.FirstOrDefault(d => d.Status == "Ready");
            if (ready is not null)
            {
                return ready.Id;
            }
        }

        var project = existing ?? await PostAsync<Ref>(http, "/api/projects", new { name });
        var v1 = await UploadAsync(http, project.Id, Path.Combine(root, pair.V1), "v1");
        var v2 = await UploadAsync(http, project.Id, Path.Combine(root, pair.V2), "v2");
        await WaitAsync(async () =>
        {
            var versions = await http.GetFromJsonAsync<List<Ref>>($"/api/projects/{project.Id}/versions", EvalSet.Json) ?? [];
            var mine = versions.Where(v => v.Id == v1 || v.Id == v2).ToList();
            return mine.Any(v => v.Status == "Failed") ? throw new InvalidOperationException($"Parsing failed for {key}.") : mine.All(v => v.Status == "Ready");
        });

        var diff = await PostAsync<Ref>(http, $"/api/projects/{project.Id}/diffs", new { fromVersionId = v1, toVersionId = v2 });
        await WaitAsync(async () =>
        {
            var status = (await http.GetFromJsonAsync<JsonElement>($"/api/diffs/{diff.Id}", EvalSet.Json)).GetProperty("run").GetProperty("status").GetString();
            return status == "Failed" ? throw new InvalidOperationException($"The diff failed for {key}.") : status == "Ready";
        });
        return diff.Id;
    }

    private static async Task<Guid> UploadAsync(HttpClient http, Guid projectId, string path, string label)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(File.OpenRead(path));
        form.Add(file, "file", Path.GetFileName(path));
        form.Add(new StringContent(label), "label");
        var res = await http.PostAsync($"/api/projects/{projectId}/versions", form);
        await EnsureAsync(res);
        return (await res.Content.ReadFromJsonAsync<Ref>(EvalSet.Json))!.Id;
    }

    private static async Task<T> PostAsync<T>(HttpClient http, string path, object body)
    {
        var res = await http.PostAsJsonAsync(path, body, EvalSet.Json);
        await EnsureAsync(res);
        return (await res.Content.ReadFromJsonAsync<T>(EvalSet.Json))!;
    }

    private static async Task EnsureAsync(HttpResponseMessage res)
    {
        if (!res.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{(int)res.StatusCode} {res.RequestMessage?.RequestUri}: {await res.Content.ReadAsStringAsync()}");
        }
    }

    private static async Task WaitAsync(Func<Task<bool>> done)
    {
        var clock = Stopwatch.StartNew();
        while (!await done())
        {
            if (clock.Elapsed > Limit)
            {
                throw new TimeoutException("Setup took longer than 5 minutes.");
            }

            await Task.Delay(1000);
        }
    }

    private sealed record Ref(Guid Id, string? Name, string? Status);
}

internal sealed record Result(EvalQuestion Question, AskReply? Reply, List<string> Failures, double Seconds)
{
    public bool Passed => Failures.Count == 0;
}

internal static class Asker
{
    private const int MaxBusyRetries = 3;

    public static async Task<Result> AskAsync(HttpClient http, Guid diffId, EvalQuestion q)
    {
        for (var attempt = 0; ; attempt++)
        {
            var clock = Stopwatch.StartNew();
            var res = await http.PostAsJsonAsync($"/api/diffs/{diffId}/ask", new { question = q.Question, history = q.History ?? [] }, EvalSet.Json);
            var seconds = clock.Elapsed.TotalSeconds;
            if (res.IsSuccessStatusCode)
            {
                var reply = (await res.Content.ReadFromJsonAsync<AskReply>(EvalSet.Json))!;
                return new Result(q, reply, Scoring.Check(q, reply), seconds);
            }

            var body = await res.Content.ReadAsStringAsync();
            var busy = res.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests;
            if (!busy || attempt >= MaxBusyRetries)
            {
                return new Result(q, null, [$"HTTP {(int)res.StatusCode}: {body}"], seconds);
            }

            var wait = Math.Min(res.Headers.RetryAfter?.Delta?.TotalSeconds ?? 30, 90);
            Console.Write($"busy, waiting {wait:0} s… ");
            await Task.Delay(TimeSpan.FromSeconds(wait));
        }
    }
}

/// <summary>Keeps the run under the provider's tokens-per-minute limit (Groq free tier: 8,000 per model).</summary>
internal sealed class Pacer(int tokensPerMinute)
{
    private readonly Queue<(DateTime At, long Tokens)> _spent = new();
    private long _total;
    private int _count;

    public void Spent(long tokens)
    {
        _spent.Enqueue((DateTime.UtcNow, tokens));
        _total += tokens;
        _count++;
    }

    public async Task WaitAsync()
    {
        var estimate = _count == 0 ? 2500 : Math.Max(1500, _total / _count);
        while (true)
        {
            while (_spent.Count > 0 && DateTime.UtcNow - _spent.Peek().At > TimeSpan.FromSeconds(60))
            {
                _spent.Dequeue();
            }

            if (_spent.Count == 0 || _spent.Sum(s => s.Tokens) + estimate <= tokensPerMinute)
            {
                return;
            }

            var wait = _spent.Peek().At.AddSeconds(61) - DateTime.UtcNow;
            Console.WriteLine($"  (pacing: waiting {wait.TotalSeconds:0} s for the tokens-per-minute limit)");
            await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1));
        }
    }
}

internal static class Report
{
    public static string ModelSlug(List<Result> results)
    {
        var model = results.Where(r => r.Reply is not null).GroupBy(r => r.Reply!.Model).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "no-answers";
        return model[(model.LastIndexOf('/') + 1)..];
    }

    public static (string Text, string Headline) Write(List<Result> results, Uri api, string? commit, string setPath)
    {
        var passed = results.Count(r => r.Passed);
        var answered = results.Where(r => r.Reply is not null).ToList();
        var tokens = answered.Select(r => r.Reply!.Tokens ?? 0).OrderBy(t => t).ToList();
        var seconds = answered.Select(r => r.Seconds).OrderBy(s => s).ToList();
        var models = answered.GroupBy(r => r.Reply!.Model).Select(g => $"`{g.Key}` ×{g.Count()}");
        var headline = $"Passed {passed}/{results.Count} ({Percent(passed, results.Count)})";

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"# Ask-the-diff eval, {DateTime.UtcNow:yyyy-MM-dd}");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **{headline}**");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Models that answered: {string.Join(", ", models)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Tokens per question: median {Median(tokens):0}, max {(tokens.Count > 0 ? tokens[^1] : 0)}, total {tokens.Sum()}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Time per question: median {Median(seconds):0.0} s, max {(seconds.Count > 0 ? seconds[^1] : 0):0.0} s");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Eval set: `{setPath}` · API: {api}{(commit is null ? "" : $" (commit {commit})")}");
        sb.AppendLine("- Checks are deterministic (tools called, facts in the answer, linked GlobalIds); no LLM judge.");
        sb.AppendLine();
        sb.AppendLine("| # | Id | Question | Result | Tools | Tokens | Time |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var (r, i) in results.Select((r, i) => (r, i + 1)))
        {
            var tools = r.Reply is null ? "" : string.Join(", ", r.Reply.Tools.Select(t => t.Name));
            var result = r.Passed ? "✅" : "❌ " + Cell(string.Join("; ", r.Failures));
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {i} | `{r.Question.Id}` | {Cell(r.Question.Question)} | {result} | {tools} | {r.Reply?.Tokens} | {r.Seconds:0.0} s |");
        }

        sb.AppendLine();
        sb.AppendLine("## Answers");
        foreach (var r in results)
        {
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"<details><summary>{(r.Passed ? "✅" : "❌")} <code>{r.Question.Id}</code>: {WebUtility.HtmlEncode(r.Question.Question)}</summary>");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(r.Reply?.Answer ?? string.Join("\n", r.Failures));
            sb.AppendLine("```");
            foreach (var t in r.Reply?.Tools ?? [])
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- `{t.Name}({t.Arguments})` → {t.Summary}");
            }

            sb.AppendLine();
            sb.AppendLine("</details>");
        }

        return (sb.ToString(), headline);
    }

    private static string Percent(int part, int all) => all == 0 ? "–" : (100.0 * part / all).ToString("0", CultureInfo.InvariantCulture) + "%";

    private static double Median(List<long> sorted) => sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];

    private static double Median(List<double> sorted) => sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}

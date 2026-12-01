using System.ClientModel;
using System.Globalization;
using IfcDelta.Api.Ai;
using IfcDelta.Api.Data;
using IfcDelta.Api.Processing;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IfcDelta.Api.Endpoints;

/// <summary><c>POST /api/diffs/{id}/ask</c>: "ask the diff" (docs/DESIGN.md, ADR 0004).</summary>
public static class AskEndpoint
{
    public const int MaxHistoryTurns = 4;

    public const int MaxTurnLength = 2000;

    public static void MapAskEndpoint(this IEndpointRouteBuilder api) =>
        api.MapPost("/diffs/{id:guid}/ask", Ask)
            .WithTags("AI")
            .RequireRateLimiting(DemoGuards.AsksPolicy);

    internal static async Task<Results<Ok<AskResponse>, NotFound, ProblemHttpResult>> Ask(
        Guid id,
        AskRequest request,
        AppDbContext db,
        AskService ask,
        AskQuota quota,
        IAiProviders providers,
        IOptions<AiOptions> options,
        HttpContext http,
        ILogger<AskService> logger,
        CancellationToken ct)
    {
        var o = options.Value;
        var question = request.Question?.Trim();
        if (string.IsNullOrEmpty(question))
        {
            return Problem(400, "Type a question.");
        }

        if (question.Length > o.MaxQuestionLength)
        {
            return Problem(400, $"Questions can be at most {o.MaxQuestionLength} characters.");
        }

        var run = await db.DiffRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (run is null)
        {
            return TypedResults.NotFound();
        }

        if (run.Status != DiffStatus.Ready)
        {
            return Problem(409, $"The diff is {run.Status}, not Ready.");
        }

        if (providers.All.Count == 0)
        {
            return Problem(503, "The AI assistant is not configured on this server.");
        }

        if (!quota.TryTake())
        {
            return Busy(http, quota.SecondsUntilReset(), "The demo's daily limit for AI questions has been reached. Please try again tomorrow.");
        }

        var history = (request.History ?? [])
            .Where(t => t.Role is "user" or "assistant" && !string.IsNullOrWhiteSpace(t.Text))
            .TakeLast(MaxHistoryTurns * 2)
            .Select(t => t with { Text = t.Text.Length > MaxTurnLength ? t.Text[..MaxTurnLength] : t.Text })
            .ToList();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(o.TimeoutSeconds));
        try
        {
            var context = await ContextAsync(db, run, ct);
            return TypedResults.Ok(await ask.AskAsync(new DiffTools(db, run), context, question, history, timeout.Token));
        }
        catch (AiBusyException ex)
        {
            return Busy(http, 60, ex.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Busy(http, 30, "The AI assistant took too long to answer. Please try again.");
        }
        catch (Exception ex) when (ex is ClientResultException or HttpRequestException)
        {
            // e.g. a bad key or a request the provider refuses: our side is fine, so not a 500.
            logger.LogError(ex, "Ask: the AI provider returned an error");
            return Problem(502, "The AI provider returned an error. Please try again later.");
        }
    }

    /// <summary>The facts every question needs, so simple questions take no tool round.</summary>
    internal static async Task<string> ContextAsync(AppDbContext db, DiffRun run, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().Where(p => p.Id == run.ProjectId).Select(p => p.Name).FirstAsync(ct);
        var versions = await db.Versions.AsNoTracking()
            .Where(v => v.Id == run.FromVersionId || v.Id == run.ToVersionId)
            .ToDictionaryAsync(v => v.Id, v => $"\"{v.Label}\" (file \"{v.FileName}\", {v.ElementCount} elements)", ct);
        return string.Create(CultureInfo.InvariantCulture, $"""
            Project: "{project}"
            From version {versions.GetValueOrDefault(run.FromVersionId)} to version {versions.GetValueOrDefault(run.ToVersionId)}.
            Counts: {run.Added} added, {run.Removed} removed, {run.Modified} modified, {run.Unchanged} unchanged.
            """);
    }

    private static ProblemHttpResult Problem(int status, string detail) => TypedResults.Problem(detail, statusCode: status);

    private static ProblemHttpResult Busy(HttpContext http, int retryAfterSeconds, string detail)
    {
        http.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        return Problem(503, detail);
    }
}

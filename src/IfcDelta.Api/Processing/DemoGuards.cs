using System.Threading.RateLimiting;
using IfcDelta.Api.Data;
using IfcDelta.Api.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IfcDelta.Api.Processing;

/// <summary>
/// Protections for a public, anonymous demo on a free hosting tier: a per-client limit on writes
/// (uploads, new projects, new diffs) and automatic deletion of uploaded projects after a while.
/// Both are off by default (see <see cref="DemoOptions"/>).
/// </summary>
public static class DemoGuards
{
    public const string WritesPolicy = "writes";

    public const string AsksPolicy = "asks";

    public static IServiceCollection AddDemoGuards(this IServiceCollection services)
    {
        services.AddRateLimiter(o =>
        {
            o.AddPolicy(WritesPolicy, ctx => PerClientPerHour(ctx, ctx.RequestServices.GetRequiredService<IOptions<DemoOptions>>().Value.WritesPerHour));
            o.AddPolicy(AsksPolicy, ctx => PerClientPerHour(ctx, ctx.RequestServices.GetRequiredService<IOptions<DemoOptions>>().Value.AsksPerHour));
            o.OnRejected = async (context, ct) =>
            {
                var demo = context.HttpContext.RequestServices.GetRequiredService<IOptions<DemoOptions>>().Value;
                var isAsk = context.HttpContext.Request.Path.Value?.EndsWith("/ask", StringComparison.Ordinal) == true;
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.HttpContext.Response.WriteAsJsonAsync(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests",
                        Detail = isAsk
                            ? $"The public demo allows {demo.AsksPerHour} AI questions per hour. Please try again later."
                            : $"The public demo allows {demo.WritesPerHour} uploads, projects or comparisons per hour. Please try again later.",
                    },
                    ct);
            };
        });
        services.AddHostedService<DemoCleanup>();
        return services;
    }

    private static RateLimitPartition<string> PerClientPerHour(HttpContext ctx, int limit) =>
        limit <= 0
            ? RateLimitPartition.GetNoLimiter("unlimited")
            : RateLimitPartition.GetFixedWindowLimiter(ClientKey(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
            });

    /// <summary>
    /// The client's IP. Behind Azure App Service / nginx the real address is the right-most X-Forwarded-For entry
    /// (added by the proxy, so the client cannot fake it); otherwise the connection's remote address.
    /// </summary>
    internal static string ClientKey(HttpContext ctx)
    {
        var forwarded = ctx.Request.Headers["X-Forwarded-For"].ToString();
        var last = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return last ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}

/// <summary>Hourly: deletes projects that are not samples once they are older than <see cref="DemoOptions.DeleteUploadsAfterHours"/>.</summary>
public sealed class DemoCleanup(IServiceScopeFactory scopes, IOptions<DemoOptions> options, TimeProvider clock, ILogger<DemoCleanup> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.DeleteUploadsAfterHours <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        try
        {
            do
            {
                try
                {
                    await CleanupAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Demo clean-up failed; will retry in an hour");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutdown
        }
    }

    /// <returns>The number of projects deleted.</returns>
    internal async Task<int> CleanupAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow().AddHours(-options.Value.DeleteUploadsAfterHours);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<IFileStore>();

        var expired = await db.Projects.Where(p => !p.IsSample && p.CreatedAt < cutoff).Select(p => p.Id).ToListAsync(ct);
        foreach (var id in expired)
        {
            // Diff runs reference versions with ON DELETE RESTRICT, so remove them first (their items cascade);
            // then the project (versions and elements cascade).
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.DiffRuns.Where(r => r.ProjectId == id).ExecuteDeleteAsync(ct);
            await db.Projects.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
            await files.DeleteFolderAsync(id.ToString(), ct);
        }

        if (expired.Count > 0)
        {
            logger.LogInformation("Demo clean-up deleted {Count} expired projects", expired.Count);
        }

        return expired.Count;
    }
}

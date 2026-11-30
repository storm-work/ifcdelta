using Microsoft.AspNetCore.SignalR;

namespace IfcDelta.Api.Processing;

/// <summary>
/// Live progress for the web UI. Clients call <see cref="Watch"/> with a project id
/// and then receive <see cref="ProgressEvent"/>s on the "progress" method.
/// </summary>
public sealed class ProgressHub : Hub
{
    public const string Path = "/hubs/progress";
    public const string Method = "progress";

    public static string GroupFor(Guid projectId) => $"project:{projectId}";

    public Task Watch(Guid projectId) => Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(projectId));

    public Task Unwatch(Guid projectId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupFor(projectId));
}

/// <summary>A status update for a version ("version") or a diff run ("diff").</summary>
/// <param name="Kind">"version" or "diff".</param>
/// <param name="Id">Version id or diff run id.</param>
/// <param name="ProjectId">Owning project.</param>
/// <param name="Status">Current status name (e.g. "Parsing", "Ready").</param>
/// <param name="Percent">0–100 while work is running, if known.</param>
/// <param name="Message">Human-readable step or error.</param>
public sealed record ProgressEvent(string Kind, Guid Id, Guid ProjectId, string Status, int? Percent, string? Message);

public interface IProgressNotifier
{
    Task NotifyAsync(ProgressEvent e, CancellationToken ct = default);
}

public sealed class SignalRProgressNotifier(IHubContext<ProgressHub> hub, ILogger<SignalRProgressNotifier> logger)
    : IProgressNotifier
{
    public async Task NotifyAsync(ProgressEvent e, CancellationToken ct = default)
    {
        try
        {
            await hub.Clients.Group(ProgressHub.GroupFor(e.ProjectId)).SendAsync(ProgressHub.Method, e, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Progress is best-effort: a failed push must never fail the job.
            logger.LogWarning(ex, "Could not push progress for {Kind} {Id}", e.Kind, e.Id);
        }
    }
}

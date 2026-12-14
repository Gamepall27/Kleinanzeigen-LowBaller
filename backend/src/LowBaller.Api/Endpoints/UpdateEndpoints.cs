using LowBaller.Infrastructure.Settings;
using LowBaller.Infrastructure.Updates;

namespace LowBaller.Api.Endpoints;

/// <summary>Automatic updates: status for the popup, "install now" and the switch to turn them off.</summary>
public static class UpdateEndpoints
{
    public static RouteGroupBuilder MapUpdateEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var updates = api.MapGroup("/updates");

        updates.MapGet("/status", (UpdateService service, HttpContext context) => TypedResults.Ok(Response(service.GetStatus(), context)))
            .WithName("GetUpdateStatus")
            .WithSummary("Installed and newest version, state of a running update.");

        updates.MapPost("/check", async (UpdateService service, HttpContext context, CancellationToken cancellationToken) =>
                TypedResults.Ok(Response(await service.CheckAsync(install: false, cancellationToken).ConfigureAwait(false), context)))
            .AddEndpointFilter<LocalOnlyFilter>()
            .WithName("CheckForUpdates")
            .WithSummary("Look for a new version now (installs it when automatic updates are on). Only from this machine.");

        updates.MapPost("/install", (UpdateService service, HttpContext context) =>
            {
                // Download and setup take a while; the popup follows /updates/status.
                _ = service.CheckAsync(install: true, CancellationToken.None);
                return TypedResults.Accepted((string?)null, Response(service.GetStatus(), context));
            })
            .AddEndpointFilter<LocalOnlyFilter>()
            .WithName("InstallUpdate")
            .WithSummary("Download and install the newest version now. Only from this machine.");

        updates.MapPut("/settings", UpdateSettings)
            .AddEndpointFilter<LocalOnlyFilter>()
            .WithName("UpdateUpdateSettings")
            .WithSummary("Turn automatic updates on or off. Only from this machine.");

        return api;
    }

    private static IResult UpdateSettings(UpdateSettingsRequest request, UserSettingsStore store, UpdateService service, HttpContext context, ILoggerFactory loggerFactory)
    {
        try
        {
            store.Update(new Dictionary<string, string?> { [$"{UpdateOptions.SectionName}:AutoInstall"] = request.AutoInstall ? "true" : "false" });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            loggerFactory.CreateLogger(typeof(UpdateEndpoints)).LogError(exception, "Saving the user settings to {Path} failed", store.FilePath);
            return TypedResults.Problem("Die Einstellungen konnten nicht gespeichert werden.", statusCode: StatusCodes.Status500InternalServerError);
        }

        return TypedResults.Ok(Response(service.GetStatus(), context));
    }

    private static UpdateStatusResponse Response(UpdateStatus status, HttpContext context) => new(
        status.State,
        status.CurrentVersion,
        status.LatestVersion,
        status.ReleaseUrl?.ToString(),
        status.AutoInstall,
        status.CanInstall,
        status.LastChecked,
        status.Progress,
        status.Message,
        LocalRequest.IsLocal(context));
}

/// <summary>Update status for the popup. CanChangeSettings: this request may install or turn updates off (same machine).</summary>
public sealed record UpdateStatusResponse(
    UpdateState State,
    string CurrentVersion,
    string? LatestVersion,
    string? ReleaseUrl,
    bool AutoInstall,
    bool CanInstall,
    DateTimeOffset? LastChecked,
    int? Progress,
    string? Message,
    bool CanChangeSettings);

public sealed record UpdateSettingsRequest(bool AutoInstall);

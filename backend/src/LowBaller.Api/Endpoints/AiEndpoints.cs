using LowBaller.Api.Contracts;
using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Ai.Runtime;
using LowBaller.Infrastructure.Settings;

namespace LowBaller.Api.Endpoints;

/// <summary>Status, warm-up and settings of the AI (mode switch in the extension popup).</summary>
public static class AiEndpoints
{
    public static RouteGroupBuilder MapAiEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var ai = api.MapGroup("/ai");

        ai.MapGet("/status", (AiStatusService status, HttpContext context) =>
                TypedResults.Ok(AiStatusResponse.From(status.GetStatus(), LocalRequest.IsLocal(context))))
            .WithName("GetAiStatus")
            .WithSummary("Mode and state of the AI (starting, loading the model, ready, error).");

        ai.MapPost("/warmup", (AiStatusService status, HttpContext context) =>
            {
                // Runs in the background; the extension polls /ai/status until the state is Ready.
                _ = status.StartWarmup();
                return TypedResults.Accepted((string?)null, AiStatusResponse.From(status.GetStatus(), LocalRequest.IsLocal(context)));
            })
            .WithName("WarmupAi")
            .WithSummary("Start the AI of the current mode (local model or Anthropic connection) before the first check.");

        ai.MapPut("/settings", UpdateSettings)
            .AddEndpointFilter<LocalOnlyFilter>()
            .WithName("UpdateAiSettings")
            .WithSummary("Switch the AI mode or store the Anthropic key. Only from this machine.")
            .ProducesValidationProblem();

        return api;
    }

    private static IResult UpdateSettings(
        UpdateAiSettingsRequest request,
        UserSettingsStore store,
        AiStatusService status,
        ILoggerFactory loggerFactory)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Mode is { } mode && !Enum.IsDefined(mode))
        {
            errors["mode"] = ["Unbekannter Modus."];
        }

        var key = request.AnthropicApiKey?.Trim();
        if (key is not null && (key.Length is < 20 or > 512 || key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))))
        {
            errors["anthropicApiKey"] = ["Das sieht nicht wie ein Anthropic-Key aus (sk-ant-…)."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var changes = new Dictionary<string, string?>();
        if (request.Mode is { } newMode)
        {
            changes[$"{AiOptions.SectionName}:Mode"] = newMode.ToString();
        }

        if (request.RemoveAnthropicApiKey)
        {
            changes["Ai:Anthropic:ApiKey"] = null;
        }
        else if (!string.IsNullOrEmpty(key))
        {
            changes["Ai:Anthropic:ApiKey"] = key;
        }

        if (changes.Count > 0)
        {
            try
            {
                store.Update(changes);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                loggerFactory.CreateLogger(typeof(AiEndpoints)).LogError(exception, "Saving the user settings to {Path} failed", store.FilePath);
                return TypedResults.Problem("Die Einstellungen konnten nicht gespeichert werden.", statusCode: StatusCodes.Status500InternalServerError);
            }
        }

        // A new key or a switch to Claude is checked right away, so the popup shows at once whether the key works.
        if (status.ActiveBackend == AiMode.Anthropic && (key is not null || request.Mode is not null))
        {
            _ = status.StartWarmup();
        }

        return TypedResults.Ok(AiStatusResponse.From(status.GetStatus(), canChangeSettings: true));
    }
}

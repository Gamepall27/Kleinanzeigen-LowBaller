using System.Text.Json.Serialization;
using LowBaller.Api;
using LowBaller.Api.Cli;
using LowBaller.Api.Endpoints;
using LowBaller.Application;
using LowBaller.Infrastructure;
using LowBaller.Infrastructure.Settings;
using Microsoft.Extensions.Hosting.WindowsServices;

// "configure": write the settings file and exit (used by the Windows setup).
if (args is ["configure", .. var configureArgs])
{
    return ConfigureCommand.Run(configureArgs, Console.Out, Console.Error);
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // As a Windows service the working directory is System32; appsettings.json lies next to the exe.
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null,
});

// Runs as the Windows service "LowBaller" when installed by the setup (no-op otherwise).
builder.Host.UseWindowsService(options => options.ServiceName = "LowBaller");

// Settings changed at runtime (AI mode, Anthropic key) or written by the setup. Last source: wins over the rest.
var userSettings = builder.Configuration.AddLowBallerUserSettings();
builder.Services.AddSingleton(userSettings);

// Structured JSON logs in containers (Logging__Format=json), readable console logs otherwise.
builder.Logging.ClearProviders();
if (string.Equals(builder.Configuration["Logging:Format"], "json", StringComparison.OrdinalIgnoreCase))
{
    builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
}
else
{
    builder.Logging.AddSimpleConsole(options => options.SingleLine = true);
}

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 512 * 1024);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddLowBallerRateLimiting(builder.Configuration);

// Restrictive CORS: only explicitly configured origins (e.g. chrome-extension://<id>).
// The extension calls the API from its service worker via host_permissions, which does not need CORS.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Length > 0)
    {
        policy.WithOrigins(allowedOrigins).WithMethods("GET", "POST").WithHeaders("Content-Type");
    }
}));

builder.Services.AddLowBallerApplication(builder.Configuration);
// Automatic updates from the GitHub releases: only the Windows service installed by the setup updates itself.
builder.Services.AddSingleton(new LowBaller.Infrastructure.Updates.UpdateEnvironment(
    CanInstall: OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService(),
    CurrentVersion: AppVersion.Numeric));
builder.Services.AddLowBallerInfrastructure(builder.Configuration);

var app = builder.Build();

// Malformed request bodies (e.g. an unknown AI mode) are the client's fault: 400, not 500.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception is BadHttpRequestException badRequest ? badRequest.StatusCode : StatusCodes.Status500InternalServerError,
});
app.UseStatusCodePages();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next(context).ConfigureAwait(false);
});
app.UseCors();
app.UseRateLimiter();

app.MapOpenApi();
app.MapHealthChecks("/health");
app.MapLowBallerApi();

await app.RunAsync().ConfigureAwait(false);
return 0;

/// <summary>Entry point marker for integration tests.</summary>
public partial class Program;

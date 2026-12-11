using System.Text.Json.Serialization;
using LowBaller.Api;
using LowBaller.Api.Endpoints;
using LowBaller.Application;
using LowBaller.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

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
builder.Services.AddLowBallerInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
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

/// <summary>Entry point marker for integration tests.</summary>
public partial class Program;

using System.Net;

namespace LowBaller.Api;

/// <summary>
/// Decides whether a request comes from this machine itself (the extension on the same PC), not from the network.
/// Settings (AI mode, Anthropic key) may only be changed locally. Requests forwarded by a reverse proxy such as
/// <c>tailscale serve</c> also arrive from 127.0.0.1, so forwarding headers mark them as remote; and a web page in the
/// browser is not the extension, so an Origin other than an extension origin is refused too.
/// </summary>
public static class LocalRequest
{
    private static readonly string[] ForwardingHeaders = ["X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "Forwarded", "X-Real-IP"];
    private static readonly string[] ExtensionSchemes = ["chrome-extension://", "moz-extension://", "extension://"];

    public static bool IsLocal(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var remote = context.Connection.RemoteIpAddress;
        if (remote is null || !IPAddress.IsLoopback(remote))
        {
            return false;
        }

        var headers = context.Request.Headers;
        if (ForwardingHeaders.Any(headers.ContainsKey)
            || headers.Keys.Any(name => name.StartsWith("Tailscale-", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var origin = headers.Origin.ToString();
        return origin.Length == 0 || ExtensionSchemes.Any(scheme => origin.StartsWith(scheme, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Refuses requests that do not come from this machine (see <see cref="LocalRequest"/>).</summary>
public sealed class LocalOnlyFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (!LocalRequest.IsLocal(context.HttpContext))
        {
            return TypedResults.Problem(
                "Die KI-Einstellungen können nur auf dem Rechner geändert werden, auf dem LowBaller läuft.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context).ConfigureAwait(false);
    }
}

namespace Dispatch.Api.Infrastructure;

internal static class SecurityHeaders
{
    // The API returns JSON only, so the strictest policy fits. The Scalar UI and the jobs dashboard
    // need scripts and styles.
    private const string ApiContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>
    /// The web app in wwwroot: its own scripts and styles only, no inline script, map tiles from
    /// OpenStreetMap, and calls to its own origin and the sign-in provider (the token exchange of the
    /// authorization code flow).
    /// </summary>
    private static string AppContentSecurityPolicy(string? authority) =>
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: https://tile.openstreetmap.org; font-src 'self'; " +
        $"connect-src 'self'{(Uri.TryCreate(authority, UriKind.Absolute, out var uri) ? $" {uri.GetLeftPart(UriPartial.Authority)}" : "")}; " +
        "frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'";

    /// <summary>Adds response headers that stop browsers from sniffing, framing or leaking the API.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                var path = context.Request.Path;
                // The driver's page may ask the phone where it is; nothing else may.
                headers["Permissions-Policy"] = "camera=(), geolocation=(self), microphone=(), payment=(), usb=()";
                if (path.StartsWithSegments("/scalar") || path.StartsWithSegments(JobsSetup.DashboardPath))
                {
                    // They set their own needs.
                }
                else if (IsApi(path))
                {
                    headers.ContentSecurityPolicy = ApiContentSecurityPolicy;
                }
                else
                {
                    var authority = context.RequestServices.GetService<Microsoft.Extensions.Options.IOptions<OidcOptions>>()?.Value.Authority;
                    headers.ContentSecurityPolicy = AppContentSecurityPolicy(authority);
                }

                return Task.CompletedTask;
            });

            await next(context);
        });

    /// <summary>The API's own paths. Everything else belongs to the web app.</summary>
    public static bool IsApi(PathString path)
    {
        if (IsVersionSegment(path) || path.StartsWithSegments("/health") || path.StartsWithSegments("/openapi"))
        {
            return true;
        }

        if (path.StartsWithSegments(Observability.PrometheusPath))
        {
            return true;
        }

        // gRPC services are on their own port, but their paths are the API's on any port.
        if (path.StartsWithSegments("/fleet.v1.Positions") || path.StartsWithSegments("/grpc.health.v1.Health")
            || path.StartsWithSegments("/grpc.reflection.v1alpha.ServerReflection"))
        {
            return true;
        }

        return false;
    }

    /// <summary>Any <c>/v{n}</c> path is the API's, also a version that does not exist, so it answers 404 and never the web app.</summary>
    private static bool IsVersionSegment(PathString path)
    {
        var value = path.Value;
        if (value is null || value.Length < 3 || value[1] is not ('v' or 'V'))
        {
            return false;
        }

        var end = value.IndexOf('/', 2);
        var segment = end < 0 ? value.AsSpan(2) : value.AsSpan(2, end - 2);
        return segment.Length > 0 && int.TryParse(segment, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _);
    }
}

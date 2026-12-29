using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Dispatch.Api.Demo;

/// <summary>
/// Wires the demo in when <c>Demo:Enabled</c> is true. Everything demo-only lives in this folder and
/// touches the app in two places: it stands in for the identity provider (<see cref="DemoIssuer"/>,
/// which <c>Oidc:Authority</c> points at) and it adds a depot per visitor (<see cref="DemoVisits"/>).
/// The dispatch code does not know it is running a demo.
/// </summary>
internal static class DemoSetup
{
    private const string VisitRateLimit = "demo-visits";

    public static bool IsDemo(this IConfiguration configuration) => configuration.GetValue<bool>($"{DemoOptions.SectionName}:Enabled");

    public static WebApplicationBuilder AddDemo(this WebApplicationBuilder builder)
    {
        if (!builder.Configuration.IsDemo())
        {
            return builder;
        }

        var services = builder.Services;
        services.AddOptions<DemoOptions>().BindConfiguration(DemoOptions.SectionName).ValidateDataAnnotations()
            .Validate<IOptions<OidcOptions>>((demo, oidc) => string.Equals(demo.Issuer, oidc.Value.Authority, StringComparison.Ordinal), "Demo:Issuer must equal Oidc:Authority.")
            .ValidateOnStart();
        services.AddSingleton<DemoIssuer>();
        services.AddSingleton<DemoVisits>();
        services.AddHostedService<DemoSweep>();
        services.AddRateLimiter(options => options.AddPolicy(VisitRateLimit, context =>
        {
            if (!context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitingOptions>>().CurrentValue.Enabled)
            {
                return RateLimitPartition.GetNoLimiter("disabled");
            }

            var perMinute = context.RequestServices.GetRequiredService<IOptions<DemoOptions>>().Value.VisitsPerMinute;
            return RateLimitPartition.GetFixedWindowLimiter(
                $"ip:{context.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
        }));
        return builder;
    }

    /// <summary>The issuer's metadata and keys, where the API's token validation looks for them.</summary>
    public static WebApplication MapDemoIssuer(this WebApplication app)
    {
        if (!app.Configuration.IsDemo())
        {
            return app;
        }

        var issuer = app.MapGroup(DemoIssuer.BasePath).AllowAnonymous().ExcludeFromDescription().DisableRateLimiting();
        issuer.MapGet("/.well-known/openid-configuration", (DemoIssuer demo) => TypedResults.Ok(demo.Discovery()));
        issuer.MapGet("/jwks", (DemoIssuer demo) => TypedResults.Ok(demo.KeySet()));
        return app;
    }

    public static void MapDemoEndpoints(this IEndpointRouteBuilder v1, IConfiguration configuration)
    {
        if (!configuration.IsDemo())
        {
            return;
        }

        v1.MapPost("/demo/visits", StartAsync).AllowAnonymous().ExcludeFromDescription().RequireRateLimiting(VisitRateLimit);
    }

    private static async Task<Results<Ok<DemoVisit>, ProblemHttpResult>> StartAsync(DemoVisits visits, CancellationToken cancellationToken)
    {
        var visit = await visits.StartAsync(cancellationToken);
        if (visit is null)
        {
            return TypedResults.Problem(
                "The demo is busy right now. Try again in a few minutes.",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Demo full",
                extensions: new Dictionary<string, object?> { ["code"] = "demo_full" });
        }

        return TypedResults.Ok(visit);
    }
}

/// <summary>On startup removes every demo depot (the new signing key ended their visits), then the ones that run out.</summary>
internal sealed class DemoSweep(IServiceScopeFactory scopes, TimeProvider time, ILogger<DemoSweep> logger) : ScopedBackgroundLoop(scopes, time, logger)
{
    private bool _started;

    protected override string Name => "Demo sweep";

    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<DemoVisits>().SweepAsync(all: !_started, cancellationToken);
        _started = true;
    }
}

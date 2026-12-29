namespace Dispatch.Api.Features.Fleet;

/// <summary>
/// Drops trail points older than <see cref="FleetLimits.TrailDays"/> days, every night. A Hangfire
/// recurring job, so the worker runs it; a second run deletes nothing more, so it is safe to repeat.
/// </summary>
internal sealed partial class TrimTrailsJob(FleetStore fleet, TimeProvider time, ILogger<TrimTrailsJob> logger) : IRecurringJob
{
    public const string Name = "trim-driver-trails";

    /// <summary>03:30 UTC, when nobody is driving.</summary>
    public const string Cron = "30 3 * * *";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var removed = await fleet.TrimTrailsAsync(time.GetUtcNow().AddDays(-FleetLimits.TrailDays), cancellationToken);
        LogTrimmed(logger, removed);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Dropped {Count} old trail points")]
    private static partial void LogTrimmed(ILogger logger, int count);
}

/// <summary>A driver asked to forget where they have been: every trail point up to <paramref name="Before"/>.</summary>
public sealed record EraseTrail(Guid DriverId, DateTimeOffset Before);

/// <summary>
/// Erases one driver's trail. A job, so a long trail never holds the request; deleting what is
/// already gone deletes nothing, so a second run is harmless.
/// </summary>
internal sealed partial class EraseTrailJob(FleetStore fleet, ILogger<EraseTrailJob> logger) : IJob<EraseTrail>
{
    public async Task RunAsync(EraseTrail args, CancellationToken cancellationToken)
    {
        var removed = await fleet.EraseTrailAsync(args.DriverId, args.Before, cancellationToken);
        LogErased(logger, removed, args.DriverId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Erased {Count} trail points of driver {DriverId}")]
    private static partial void LogErased(ILogger logger, int count, Guid driverId);
}

/// <summary>
/// Takes drivers off shift whose phone has been silent for <see cref="SilentFor"/>, so the board never
/// shows a stale position as current. A loop in the API rather than a worker job: ending a shift
/// publishes an integration event through the outbox, and only the API has the message bus. One
/// instance at a time, through the distributed lock.
/// </summary>
internal sealed partial class SilentShiftsLoop(IServiceScopeFactory scopes, TimeProvider time, ILogger<SilentShiftsLoop> logger)
    : ScopedBackgroundLoop(scopes, time, logger)
{
    public static readonly TimeSpan SilentFor = TimeSpan.FromHours(2);

    protected override string Name => "silent-shifts";

    protected override TimeSpan Interval => TimeSpan.FromMinutes(5);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var held = await services.GetRequiredService<IDistributedLock>().TryAcquireAsync(Name, cancellationToken);
        if (held is null)
        {
            return;
        }

        var fleet = services.GetRequiredService<FleetStore>();
        var shifts = services.GetRequiredService<FleetService>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        foreach (var driver in await fleet.SilentOnShiftAsync(now - SilentFor, cancellationToken))
        {
            if (await shifts.SetShiftAsync(driver, onShift: false, automatic: true, cancellationToken))
            {
                LogEnded(logger, driver.Id);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Driver {DriverId} taken off shift: no position for two hours")]
    private static partial void LogEnded(ILogger logger, Guid driverId);
}

internal static class FleetSetup
{
    /// <summary>What both the API and the worker need: the stores and the nightly trail trim.</summary>
    /// <summary>The fleet's jobs. Called by the API, which queues them, and the worker, which runs them.</summary>
    public static IServiceCollection AddFleetJobs(this IServiceCollection services)
    {
        services.AddScoped<EraseTrailJob>();
        return services.AddRecurringJob<TrimTrailsJob>(TrimTrailsJob.Name, TrimTrailsJob.Cron);
    }
}

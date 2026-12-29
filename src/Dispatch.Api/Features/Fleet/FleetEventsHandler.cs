using Wolverine;

namespace Dispatch.Api.Features.Fleet;

/// <summary>Reacts to the fleet module's events.</summary>
public static class FleetEventsHandler
{
    /// <summary>A driver who goes off shift with parcels still on them leaves work for a dispatcher.</summary>
    public static Task Handle(DriverShiftEnded ended, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(ended, envelope, services, cancellationToken));

    private static async Task HandleAsync(DriverShiftEnded ended, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken)
    {
        if (ended.OpenStops == 0)
        {
            return;
        }

        var fleet = services.GetRequiredService<FleetStore>();
        var driver = await fleet.FindDriverAsync(ended.DriverId, cancellationToken);
        var dispatchers = await fleet.DispatcherUserIdsAsync(ended.DepotId, cancellationToken);
        var notifier = services.GetRequiredService<INotifier>();
        var how = ended.Automatic ? "was taken off shift after their phone went quiet" : "ended their shift";
        await services.GetRequiredService<JobIdempotency>().RunOnceAsync("shift-ended", envelope.Id.ToString(), async token =>
        {
            foreach (var userId in dispatchers)
            {
                await notifier.NotifyAsync(
                    userId,
                    NotificationTypes.ShiftEndedWithStops,
                    $"{driver?.Name ?? "A driver"} is off shift",
                    $"{driver?.Name ?? "The driver"} {how} with {ended.OpenStops} parcel(s) still on them.",
                    "/dispatch",
                    token);
            }
        }, cancellationToken);
    }
}

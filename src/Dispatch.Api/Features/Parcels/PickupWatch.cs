using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.Persistence.Sagas;

namespace Dispatch.Api.Features.Parcels;

/// <summary>
/// A long-running workflow, as a saga: when a parcel is assigned, wait; if the driver has not picked
/// it up within <see cref="MessagingOptions.PickupDueSeconds"/>, the depot's dispatchers hear about it.
/// Its state is saved between messages, so the wait survives restarts. A reassignment ends this watch
/// (the parcel is unassigned first) and starts a new one.
/// </summary>
/// <remarks>
/// Wolverine gives the messages a saga handles to the saga alone: another handler of them is never
/// called. So the watch also does the rest of what those four events mean, through
/// <see cref="ParcelEventsHandler"/>.
/// </remarks>
public sealed class PickupWatch : Saga
{
    /// <summary>The parcel's id, which identifies the saga.</summary>
    public Guid Id { get; set; }

    public Guid DepotId { get; set; }

    public Guid DriverId { get; set; }

    public string TrackingCode { get; set; } = "";

    /// <summary>Starts the watch. Also does what every assignment does (<see cref="ParcelEventsHandler"/>).</summary>
    public static async Task<(PickupWatch, PickupDue)> Start(
        ParcelAssigned assigned, Envelope envelope, IServiceScopeFactory scopes, IOptions<MessagingOptions> options, CancellationToken cancellationToken)
    {
        await ParcelEventsHandler.OnAsync(assigned, envelope, scopes, cancellationToken);
        return (new PickupWatch { Id = assigned.ParcelId, DepotId = assigned.DepotId, DriverId = assigned.DriverId, TrackingCode = assigned.TrackingCode },
            new PickupDue(assigned.ParcelId, TimeSpan.FromSeconds(options.Value.PickupDueSeconds)));
    }

    public async Task Handle(
        [SagaIdentityFrom(nameof(ParcelPickedUp.ParcelId))] ParcelPickedUp pickedUp, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        await ParcelEventsHandler.OnAsync(pickedUp, envelope, scopes, cancellationToken);
        MarkCompleted();
    }

    public async Task Handle(
        [SagaIdentityFrom(nameof(ParcelUnassigned.ParcelId))] ParcelUnassigned unassigned, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        await ParcelEventsHandler.OnAsync(unassigned, envelope, scopes, cancellationToken);
        MarkCompleted();
    }

    public async Task Handle(
        [SagaIdentityFrom(nameof(ParcelCancelled.ParcelId))] ParcelCancelled cancelled, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        await ParcelEventsHandler.OnAsync(cancelled, envelope, scopes, cancellationToken);
        MarkCompleted();
    }

    /// <summary>The wait is over and the parcel is still waiting at the shop.</summary>
    public PickupOverdue Handle(PickupDue _)
    {
        MarkCompleted();
        return new PickupOverdue(Id, DepotId, DriverId, TrackingCode);
    }

    // Events for parcels with no watch running (a cancel before assignment, a duplicate): the rest still happens.
    public static Task NotFound(ParcelPickedUp pickedUp, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        ParcelEventsHandler.OnAsync(pickedUp, envelope, scopes, cancellationToken);

    public static Task NotFound(ParcelUnassigned unassigned, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        ParcelEventsHandler.OnAsync(unassigned, envelope, scopes, cancellationToken);

    public static Task NotFound(ParcelCancelled cancelled, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        ParcelEventsHandler.OnAsync(cancelled, envelope, scopes, cancellationToken);

    /// <summary>The saga's own timer. Dropped when its saga has already ended.</summary>
    public sealed record PickupDue(Guid Id, TimeSpan After) : TimeoutMessage(After);
}

/// <summary>An assigned parcel nobody picked up in time.</summary>
public sealed record PickupOverdue(Guid ParcelId, Guid DepotId, Guid DriverId, string TrackingCode);

public static class PickupOverdueHandler
{
    /// <summary>Tells every dispatcher of the depot, once per parcel and assignment.</summary>
    public static Task Handle(PickupOverdue overdue, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(overdue, envelope, services, cancellationToken));

    private static async Task HandleAsync(PickupOverdue overdue, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken)
    {
        var fleet = services.GetRequiredService<FleetStore>();
        var driver = await fleet.FindDriverAsync(overdue.DriverId, cancellationToken);
        var dispatchers = await fleet.DispatcherUserIdsAsync(overdue.DepotId, cancellationToken);
        var notifier = services.GetRequiredService<INotifier>();
        await services.GetRequiredService<JobIdempotency>().RunOnceAsync("pickup-overdue", envelope.Id.ToString(), async token =>
        {
            foreach (var userId in dispatchers)
            {
                await notifier.NotifyAsync(
                    userId,
                    NotificationTypes.PickupOverdue,
                    $"Not picked up: {overdue.TrackingCode}",
                    $"{driver?.Name ?? "The driver"} has not picked this parcel up yet. Call them or give it to someone else.",
                    $"/dispatch?parcel={overdue.ParcelId}",
                    token);
            }
        }, cancellationToken);
    }
}

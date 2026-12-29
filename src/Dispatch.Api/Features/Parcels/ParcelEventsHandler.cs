using Wolverine;

namespace Dispatch.Api.Features.Parcels;

/// <summary>
/// Reacts to the parcels module's integration events, which arrive through RabbitMQ after the change
/// committed. A delivery can come twice (a crash before the acknowledgement), so every step is safe to
/// repeat: the fleet's stop list is set rather than counted, and webhooks and notifications go out
/// once per message id (<see cref="JobIdempotency"/>).
/// </summary>
/// <remarks>
/// Wolverine hands a message that starts or reaches a saga to the saga alone, so a second handler of
/// ParcelAssigned, ParcelUnassigned, ParcelPickedUp or ParcelCancelled here would never run. For
/// those four, <see cref="PickupWatch"/> calls the <c>OnAsync</c> methods below.
/// </remarks>
public static class ParcelEventsHandler
{
    public static Task Handle(ParcelBooked message, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(message, envelope, services, cancellationToken));

    private static Task HandleAsync(ParcelBooked message, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken) =>
        ReactAsync(services, envelope, message.ParcelId, AppEventTypes.ParcelBooked, message.At, null, cancellationToken);

    /// <summary>Called by <see cref="PickupWatch"/>, the one handler of this message (see there).</summary>
    internal static Task OnAsync(ParcelAssigned message, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(message, envelope, services, cancellationToken));

    private static async Task HandleAsync(ParcelAssigned message, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<FleetStore>().AddStopAsync(message.DriverId, message.ParcelId, message.At, cancellationToken);
        await ReactAsync(services, envelope, message.ParcelId, AppEventTypes.ParcelAssigned, message.At, async token =>
        {
            if (await services.GetRequiredService<FleetStore>().FindDriverAsync(message.DriverId, token) is { UserId: { } userId })
            {
                await services.GetRequiredService<INotifier>().NotifyAsync(
                    userId,
                    NotificationTypes.ParcelAssigned,
                    $"New stop: {message.TrackingCode}",
                    "A parcel was added to your stops. Pick it up at the shop.",
                    "/driver",
                    token);
            }
        }, cancellationToken);
    }

    /// <summary>Called by <see cref="PickupWatch"/>, the one handler of this message (see there).</summary>
    internal static Task OnAsync(ParcelUnassigned message, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(message, envelope, services, cancellationToken));

    private static async Task HandleAsync(ParcelUnassigned message, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<FleetStore>().RemoveStopAsync(message.ParcelId, cancellationToken);
        await ReactAsync(services, envelope, message.ParcelId, AppEventTypes.ParcelUnassigned, message.At, null, cancellationToken);
    }

    /// <summary>Called by <see cref="PickupWatch"/>, the one handler of this message (see there).</summary>
    internal static Task OnAsync(ParcelPickedUp message, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(message, envelope, services, cancellationToken));

    private static Task HandleAsync(ParcelPickedUp message, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken) =>
        ReactAsync(services, envelope, message.ParcelId, AppEventTypes.ParcelPickedUp, message.At, null, cancellationToken);

    public static Task Handle(ParcelDelivered message, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(message, envelope, services, cancellationToken));

    private static async Task HandleAsync(ParcelDelivered message, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<FleetStore>().RemoveStopAsync(message.ParcelId, cancellationToken);
        await ReactAsync(services, envelope, message.ParcelId, AppEventTypes.ParcelDelivered, message.At, null, cancellationToken);
    }

    public static Task Handle(ParcelFailed message, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(message, envelope, services, cancellationToken));

    private static async Task HandleAsync(ParcelFailed message, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<FleetStore>().RemoveStopAsync(message.ParcelId, cancellationToken);
        await ReactAsync(services, envelope, message.ParcelId, AppEventTypes.ParcelFailed, message.At, null, cancellationToken);
    }

    /// <summary>Called by <see cref="PickupWatch"/>, the one handler of this message (see there).</summary>
    internal static Task OnAsync(ParcelCancelled message, Envelope envelope, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => HandleAsync(message, envelope, services, cancellationToken));

    private static async Task HandleAsync(ParcelCancelled message, Envelope envelope, IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<FleetStore>().RemoveStopAsync(message.ParcelId, cancellationToken);
        await ReactAsync(services, envelope, message.ParcelId, AppEventTypes.ParcelCancelled, message.At, null, cancellationToken);
    }

    /// <summary>
    /// Hands the parcel as it is now to webhooks and search (<see cref="AppEvents"/>), with the shop's
    /// account as the event's user, so only that shop's webhook subscriptions get it. Runs once per
    /// message; <paramref name="extra"/> runs inside the same once.
    /// </summary>
    private static async Task ReactAsync(
        IServiceProvider services,
        Envelope envelope,
        Guid parcelId,
        string type,
        DateTimeOffset at,
        Func<CancellationToken, Task>? extra,
        CancellationToken cancellationToken)
    {
        var store = services.GetRequiredService<ParcelStore>();
        if (await store.FindAsync(parcelId, cancellationToken) is not { } parcel)
        {
            return;
        }

        var shop = await store.FindShopAsync(parcel.ShopId, cancellationToken);
        var appEvent = new AppEvent(type, shop?.UserId, new ParcelAppEvent(ParcelViews.ToWebhookData(parcel, at), parcel.DepotId, shop?.Name));
        await services.GetRequiredService<JobIdempotency>().RunOnceAsync("parcel-event", envelope.Id.ToString(), async token =>
        {
            await services.GetRequiredService<AppEvents>().PublishAsync(appEvent, token);
            if (extra is not null)
            {
                await extra(token);
            }
        }, cancellationToken);
    }
}

/// <summary>
/// What a parcel event carries inside the app. Webhook subscribers get only <see cref="Data"/>
/// (see <c>WebhookEventSink</c>); search also needs the depot and shop to know who may find it.
/// </summary>
internal sealed record ParcelAppEvent(ParcelWebhookData Data, Guid DepotId, string? ShopName);

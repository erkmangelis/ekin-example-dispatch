using System.Text.Json;
using System.Text.Json.Serialization;
using Wolverine.EntityFrameworkCore;

namespace Dispatch.Api.Common;

/// <summary>Event types the app publishes. Clients and webhook subscribers see these names.</summary>
internal static class AppEventTypes
{
    public const string ParcelBooked = "parcel.booked";
    public const string ParcelAssigned = "parcel.assigned";
    public const string ParcelUnassigned = "parcel.unassigned";
    public const string ParcelPickedUp = "parcel.picked_up";
    public const string ParcelDelivered = "parcel.delivered";
    public const string ParcelFailed = "parcel.failed";
    public const string ParcelCancelled = "parcel.cancelled";

    public static readonly string[] All = [ParcelBooked, ParcelAssigned, ParcelUnassigned, ParcelPickedUp, ParcelDelivered, ParcelFailed, ParcelCancelled];
}

/// <summary>
/// Something that happened, for webhook subscribers.
/// </summary>
/// <param name="Type">One of <see cref="AppEventTypes"/>.</param>
/// <param name="UserId">The user it belongs to, or null when it is for everyone.</param>
/// <param name="Data">The payload, serialized as JSON. Use a response record, never an entity.</param>
internal sealed record AppEvent(string Type, string? UserId, object Data)
;

/// <summary>One listener. Each feature that reacts to events registers one.</summary>
internal interface IAppEventSink
{
    Task HandleAsync(AppEvent appEvent, DateTimeOffset occurredAt, CancellationToken cancellationToken);
}

/// <summary>
/// Hands an event to every <see cref="IAppEventSink"/>. Publish after the change is saved: a listener
/// that fails is logged and the others still run, so a failed listener never undoes the change.
/// With messaging, publish through the outbox instead, in the transaction of the change
/// (<see cref="PublishAsync(IDbContextOutbox{AppDbContext}, AppEvent)"/>): the event is saved
/// with the change and handed to the listeners after the commit, also when the app stops in between.
/// </summary>
internal sealed partial class AppEvents(IEnumerable<IAppEventSink> sinks, TimeProvider time, ILogger<AppEvents> logger)
{
    public Task PublishAsync(AppEvent appEvent, CancellationToken cancellationToken) =>
        HandOutAsync(appEvent, time.GetUtcNow(), cancellationToken);

    /// <summary>
    /// Stores the event in the outbox with the change the transaction saves. After the commit it reaches
    /// the listeners through <see cref="AppEventMessageHandler"/>, once the app is up again if it stopped
    /// in between. Delivery is at least once, so listeners must cope with an event twice. See docs/messaging.md.
    /// </summary>
    public ValueTask PublishAsync(IDbContextOutbox<AppDbContext> outbox, AppEvent appEvent)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(appEvent);
        var type = appEvent.Data.GetType();
        return outbox.PublishAsync(new AppEventMessage(
            appEvent.Type,
            appEvent.UserId,
            $"{type.FullName}, {type.Assembly.GetName().Name}",
            JsonSerializer.Serialize(appEvent.Data, type, AppEventMessage.Json),
            time.GetUtcNow())
        {
        });
    }

    /// <summary>An event from the outbox, in a scope of its own: back to an <see cref="AppEvent"/>, then to the listeners.</summary>
    internal Task DeliverAsync(AppEventMessage message, CancellationToken cancellationToken)
    {
        var data = JsonSerializer.Deserialize(message.Data, AppEventMessage.DataTypeOf(message.DataType), AppEventMessage.Json)
            ?? throw new InvalidOperationException($"Event {message.Type} has no data.");
        return HandOutAsync(new AppEvent(message.Type, message.UserId, data)
        {
        }, message.OccurredAt, cancellationToken);
    }

    private async Task HandOutAsync(AppEvent appEvent, DateTimeOffset occurredAt, CancellationToken cancellationToken)
    {
        foreach (var sink in sinks)
        {
            try
            {
                await sink.HandleAsync(appEvent, occurredAt, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogSinkFailed(logger, appEvent.Type, sink.GetType().Name, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Event {EventType} was not handed to {Sink}")]
    private static partial void LogSinkFailed(ILogger logger, string eventType, string sink, Exception exception);
}

/// <summary>
/// An <see cref="AppEvent"/> on its way through the outbox to the API, which hands it to the listeners.
/// Public because Wolverine's generated code sees only public types. The data travels as JSON with
/// the name of its type, which must be one of the app's own.
/// </summary>
public sealed record AppEventMessage(string Type, string? UserId, string DataType, string Data, DateTimeOffset OccurredAt)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>The data's type, only from the app's own assemblies: a stored name never loads anything else.</summary>
    internal static Type DataTypeOf(string name)
    {
        var assembly = name[(name.LastIndexOf(',') + 1)..].Trim();
        var root = typeof(AppEventMessage).Assembly.GetName().Name!.Split('.')[0];
        if (assembly != root && !assembly.StartsWith(root + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Event data type {name} is not one of the app's.");
        }

        return System.Type.GetType(name, throwOnError: true)!;
    }
}

/// <summary>Hands outbox events to the listeners. Wolverine finds handlers by the name ending in Handler.</summary>
public sealed class AppEventMessageHandler
{
    public static Task Handle(AppEventMessage message, IServiceScopeFactory scopes, CancellationToken cancellationToken) =>
        MessageScope.RunAsync(scopes, services => services.GetRequiredService<AppEvents>().DeliverAsync(message, cancellationToken));
}

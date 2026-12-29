using System.ComponentModel.DataAnnotations;

namespace Dispatch.Api.Infrastructure.Messaging;

/// <summary>Messaging settings, bound from the <c>Messaging</c> section.</summary>
/// <remarks>Public because Wolverine compiles its handler code into an assembly of its own, which sees only public types.</remarks>
public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>The name of the RabbitMQ connection string: <c>ConnectionStrings:Messaging</c>, such as <c>amqp://user:password@host:5672</c>.</summary>
    public const string ConnectionName = "Messaging";

    /// <summary>
    /// The exchange this service publishes its integration events to. Other services bind their own
    /// queues to it; this service never needs to know who they are.
    /// </summary>
    public const string Exchange = "dispatch.events";

    /// <summary>The queue this service reads its messages from.</summary>
    public const string Queue = "dispatch";

    /// <summary>Wolverine's tables (outbox, inbox, scheduled messages, saga state) live in this schema, apart from the app's.</summary>
    public const string Schema = "wolverine";

    /// <summary>Create the exchange and the queue at startup. Turn it off where an operator owns the broker's topology.</summary>
    public bool AutoProvision { get; set; } = true;

    /// <summary>How long after an assignment a parcel not yet picked up is overdue (see <c>PickupWatch</c>).</summary>
    /// <remarks>Seconds, so tests can wait a moment instead of minutes. 2700 is 45 minutes.</remarks>
    [Range(1, 86400)]
    public int PickupDueSeconds { get; set; } = 2700;
}

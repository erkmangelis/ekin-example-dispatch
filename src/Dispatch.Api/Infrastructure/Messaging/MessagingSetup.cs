using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

namespace Dispatch.Api.Infrastructure.Messaging;

internal static class MessagingSetup
{
    /// <summary>
    /// Wolverine over RabbitMQ. Integration events go out through a transactional outbox: they are
    /// saved in the same transaction as the change they describe, and sent after it commits, so an
    /// event is never lost and never sent for a change that rolled back. Incoming messages pass an
    /// inbox in the database that drops duplicates, and scheduled messages and saga state are kept
    /// there too, so all of it survives restarts of the app and of the broker.
    /// </summary>
    public static WebApplicationBuilder AddMessaging(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<MessagingOptions>()
            .BindConfiguration(MessagingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        var autoProvision = builder.Configuration.GetValue($"{MessagingOptions.SectionName}:{nameof(MessagingOptions.AutoProvision)}", true);

        builder.Host.UseWolverine(options =>
        {
            // Handlers and sagas are found in this assembly, also when tests host the app.
            options.ApplicationAssembly = typeof(MessagingSetup).Assembly;

            // One handler per message type. Wolverine 6 quietly combines two into one chain, Wolverine 7
            // splits them, and a saga takes its messages alone: a second handler of a saga's message is
            // never called. Fail at startup instead of losing work.
            options.AssertNoCombinedHandlers();

            // The outbox, the inbox and scheduled messages, in the app's database. Wolverine creates
            // and updates its own tables at startup; they are left out of the EF Core migrations.
            options.PersistMessagesWithPostgresqlUsingNamedConnection("Default", MessagingOptions.Schema);
            options.UseEntityFrameworkCoreTransactions();

            var rabbit = options.UseRabbitMqUsingNamedConnection(MessagingOptions.ConnectionName);
            if (autoProvision)
            {
                rabbit.AutoProvision();
            }

            // Integration events: what other services may react to. They go to a fanout exchange, and
            // this service's own queue is bound to it like any other subscriber's.
            options.PublishMessage<ParcelBooked>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<ParcelAssigned>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<ParcelUnassigned>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<ParcelPickedUp>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<ParcelDelivered>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<ParcelFailed>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<ParcelCancelled>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<DriverShiftStarted>().ToRabbitExchange(MessagingOptions.Exchange);
            options.PublishMessage<DriverShiftEnded>().ToRabbitExchange(MessagingOptions.Exchange);
            // One message at a time, in the order they arrived: a parcel's ParcelUnassigned is never
            // handled after the ParcelAssigned that followed it, which the fleet's stop list and the
            // pickup watch rely on. Raise it for throughput only with handlers that do not care about order.
            options.ListenToRabbitQueue(MessagingOptions.Queue, queue => queue.BindExchange(MessagingOptions.Exchange))
                .Sequential();

            options.Policies.UseDurableOutboxOnAllSendingEndpoints();
            options.Policies.UseDurableInboxOnAllListeners();
            options.Policies.UseDurableLocalQueues();

            // Handler code is generated and compiled at startup (WolverineFx.RuntimeCompilation).
            // For faster cold starts, generate it ahead of time; see docs/messaging.md.
        });

        return builder;
    }
}
